using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog;
using Erp.Modules.Catalog.Contracts.Prices;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Catalog.Endpoints;
using Erp.Modules.Currencies.Endpoints;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Parties.Endpoints;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Catalog;

/// <summary>Productos, unidades y precios con Erp.Api y PostgreSQL reales.</summary>
public sealed class CatalogApiTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Denied = "auth.permission_denied";
    private const string Stale = "concurrency.conflict";
    private const string ProductNotFound = "catalog.product.not_found";
    private const string Products = CatalogEndpoints.RoutePrefix + "/products";
    private const string Uoms = CatalogEndpoints.RoutePrefix + "/uoms";
    private const string Categories = CatalogEndpoints.RoutePrefix + "/categories";
    private const string PriceLists = CatalogEndpoints.RoutePrefix + "/price-lists";
    private const string Prices = CatalogEndpoints.RoutePrefix + "/prices";
    private const string OneUnit = "unit=unit&quantity=1";

    private readonly FakeStock _stock = new();
    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture, configure: services =>
        {
            // Lo que aportarán Inventario y los paquetes de país.
            services.AddSingleton<IProductStock>(_stock);
            services.AddProductTaxCategories(
                new ProductTaxCategoryDefinition("sample.general"),
                new ProductTaxCategoryDefinition("sample.general", ProductTaxCategoryKind.Withholding));
        });
        _admin = await CreateAdministratorAsync();
        _client = _api.ClientFor(_admin);
        foreach (var currency in new[] { "COP", "USD" })
        {
            using var enabled = await SendAsync("PUT", $"{CurrenciesEndpoints.Route}/{currency}", new { rounding = "half_up", isActive = true });
            enabled.StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    public async ValueTask DisposeAsync() => await _api.DisposeAsync();

    [Fact]
    public async Task A_product_with_a_box_a_variant_and_a_price_is_resolved()
    {
        var shirt = await CreateProductAsync("CAM", "Camisa polo");
        (await SaveUnitAsync(shirt.Id, "box", 12)).Factor.ShouldBe(12);
        var medium = await CreateVariantAsync(shirt.Id, "CAM-M-R", ("Talla", "M"), ("Color", "Rojo"));
        (medium.Name, medium.ParentId).ShouldBe(("Camisa polo M / Rojo", shirt.Id));
        var list = await CreateListAsync("General", isDefault: true);
        await RegisterAsync(list.Id, shirt.Id, "50000", "2026-01-01");
        await RegisterAsync(list.Id, shirt.Id, "45000", "2026-01-01", min: "24");

        var one = await ResolveAsync(medium.Id);
        (one.UnitPrice, one.BaseQuantity, one.PricedUnit, one.PriceListName).ShouldBe((50000, 1, "unit", "General"));
        var boxes = await ResolveAsync(medium.Id, "unit=box&quantity=2");
        (boxes.UnitPrice, boxes.BaseQuantity, boxes.MinQuantity, boxes.PricedUnit).ShouldBe((540000, 24, 24, "unit"));

        // Un precio propio de la caja manda sobre el deducido.
        await RegisterAsync(list.Id, medium.Id, "500000", "2026-01-01", unit: "box");
        (await ResolveAsync(medium.Id, "unit=box&quantity=2")).UnitPrice.ShouldBe(500000);

        var detail = await GetAsync<ProductDetailResponse>($"{Products}/{medium.Id}");
        (detail.Parent!.Id, detail.Units.Single().Unit).ShouldBe((shirt.Id, "box"), "La variante usa las unidades de su producto.");
        var rows = await GetAsync<CursorPage<PriceRowResponse>>($"{Prices}?productId={medium.Id}&on=2026-05-01");
        rows.Items.Select(r => r.Price.Price).ShouldBe([45000m, 50000m, 500000m], ignoreOrder: true, "También los de su producto principal.");
    }

    [Fact]
    public async Task Many_prices_are_resolved_in_order_each_with_its_own_answer_and_without_more_queries_than_one()
    {
        var shirt = await CreateProductAsync("CAM", "Camisa polo");
        await SaveUnitAsync(shirt.Id, "box", 12);
        var medium = await CreateVariantAsync(shirt.Id, "CAM-M", ("Talla", "M"));
        var unpriced = await CreateProductAsync("SIN-PRECIO", "Sin precio");
        var general = await CreateListAsync("General", isDefault: true);
        await RegisterAsync(general.Id, shirt.Id, "50000", "2026-01-01");
        await RegisterAsync(general.Id, shirt.Id, "45000", "2026-01-01", min: "24");
        PriceRequest[] requests =
        [
            Request(medium.Id), Request(Guid.CreateVersion7()), Request(shirt.Id, "box", 2), Request(shirt.Id, "kg"),
            Request(unpriced.Id), Request(shirt.Id, quantity: 0), Request(medium.Id), Request(shirt.Id, date: "2025-12-31"),
        ];

        var many = await ResolveManyAsync(requests);

        many.Select(r => r.IsSuccess ? r.Value.UnitPrice.ToString("0", System.Globalization.CultureInfo.InvariantCulture) : r.Error.Code).ShouldBe(
        [
            "50000", ProductNotFound, "540000", "catalog.price.unit_not_for_sale", "catalog.price.not_found", "catalog.price.quantity_required",
            "50000", "catalog.price.not_found",
        ]);
        (await ResolveManyAsync([])).ShouldBeEmpty();

        var one = await CountAsync(requests[..1]);
        one.ShouldBeGreaterThan(0);
        (await CountAsync(requests)).ShouldBeLessThan(one + requests.Length - 1, "Una consulta por línea sumaría al menos una por cada una de las otras.");

        // La menor de varias: una conexión recién abierta agrega sus propias consultas.
        async Task<int> CountAsync(PriceRequest[] wanted)
        {
            var counts = new List<int>();
            for (var i = 0; i < 3; i++)
            {
                counts.Add(await RecordedQueries.CountAsync(() => ResolveManyAsync(wanted)));
            }

            return counts.Min();
        }

        static PriceRequest Request(Guid product, string unit = "unit", decimal quantity = 1, string date = "2026-05-01") =>
            new(product, unit, quantity, "COP", DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), null);
    }

    [Fact]
    public async Task The_price_depends_on_the_date_and_the_currency()
    {
        var product = await CreateProductAsync("A", "Aceite");
        var pesos = await CreateListAsync("Pesos", isDefault: true);
        var dollars = await CreateListAsync("Dólares", "USD", isDefault: true, includesTax: true);
        var first = await RegisterAsync(pesos.Id, product.Id, "1000", "2026-01-01");
        await RegisterAsync(pesos.Id, product.Id, "1100", "2026-07-01");
        await RegisterAsync(dollars.Id, product.Id, "0.12345678", "2026-01-01", "2026-12-31");

        (await ResolveAsync(product.Id, date: "2026-06-30")).UnitPrice.ShouldBe(1000);
        (await ResolveAsync(product.Id, date: "2026-07-01")).UnitPrice.ShouldBe(1100);
        var dollar = await ResolveAsync(product.Id, OneUnit, "USD", "2026-12-31");
        (dollar.UnitPrice, dollar.IncludesTax).ShouldBe((0.12345678m, true));
        (await ResolveErrorAsync(product.Id, "2025-12-31")).ShouldBe("catalog.price.not_found");
        (await ResolveErrorAsync(product.Id, "2027-01-01", "USD")).ShouldBe("catalog.price.not_found");

        (await CodeAsync("POST", Prices, HttpStatusCode.Conflict, Price(pesos.Id, product.Id, "1", "2026-01-01")))
            .ShouldBe("catalog.price.validity_overlap");
        var closed = (await GetAsync<CursorPage<PriceRowResponse>>($"{Prices}?priceListId={pesos.Id}&on=2026-02-01")).Items.Single().Price;
        (closed.Id, closed.ValidTo).ShouldBe((first.Id, new DateOnly(2026, 6, 30)));

        // Cerrar antes deja un hueco sin precio; con una versión vieja, no se toca.
        (await CodeAsync("PUT", $"{Prices}/{first.Id}", HttpStatusCode.Conflict, new { validTo = "2026-05-31", rowVersion = first.RowVersion }))
            .ShouldBe(Stale);
        await OkAsync<PriceResponse>("PUT", $"{Prices}/{first.Id}", new { validTo = "2026-05-31", rowVersion = closed.RowVersion });
        (await ResolveErrorAsync(product.Id, "2026-06-15")).ShouldBe("catalog.price.not_found");
        await DeleteAsync($"{Prices}/{first.Id}");
        (await ResolveErrorAsync(product.Id, "2026-02-01")).ShouldBe("catalog.price.not_found");
        (await GetAsync<CursorPage<PriceRowResponse>>($"{Prices}?priceListId={pesos.Id}")).Items.Count
            .ShouldBe(2, "El anulado queda en el historial.");
    }

    [Fact]
    public async Task The_list_of_the_customer_goes_first_and_the_default_one_completes_it()
    {
        var (oil, rice) = (await CreateProductAsync("A", "Aceite"), await CreateProductAsync("B", "Arroz"));
        var general = await CreateListAsync("General", isDefault: true);
        var wholesale = await CreateListAsync("Mayorista");
        await RegisterAsync(general.Id, oil.Id, "1000", "2026-01-01");
        await RegisterAsync(general.Id, rice.Id, "500", "2026-01-01");
        await RegisterAsync(wholesale.Id, oil.Id, "800", "2026-01-01");
        (await GetAsync<PartyOptionsResponse>(PartiesEndpoints.Route + "/options")).PriceLists.Select(l => l.Name)
            .ShouldBe(["General", "Mayorista"], "La ficha del tercero las ofrece.");
        var customer = await OkAsync<PartyResponse>(
            "POST",
            PartiesEndpoints.Route,
            new { kind = "organization", idType = "tax_id", idNumber = "900", legalName = "Cliente", isActive = true },
            HttpStatusCode.Created);
        await OkAsync<PartyRoleResponse>(
            "PUT", $"{PartiesEndpoints.Route}/{customer.Id}/roles/customer", new { isActive = true, priceListId = wholesale.Id });
        var sale = $"{OneUnit}&partyId={customer.Id}";

        (await ResolveAsync(oil.Id, sale)).UnitPrice.ShouldBe(800);
        (await ResolveAsync(rice.Id, sale)).UnitPrice.ShouldBe(500);
        (await ResolveAsync(oil.Id)).UnitPrice.ShouldBe(1000);

        await OkAsync<CatalogPriceListResponse>(
            "PUT", $"{PriceLists}/{wholesale.Id}", List("Mayorista", isActive: false, rowVersion: wholesale.RowVersion));
        (await ResolveAsync(oil.Id, sale)).UnitPrice.ShouldBe(1000, "Su lista dejó de regir.");
    }

    [Fact]
    public async Task There_is_only_one_default_list_per_currency()
    {
        var first = await CreateListAsync("Uno", isDefault: true);
        var second = await CreateListAsync("Dos", isDefault: true);
        var dollars = await CreateListAsync("Tres", "USD", isDefault: true);
        (await DefaultsAsync()).ShouldBe([second.Id, dollars.Id], ignoreOrder: true);

        var current = (await ListsAsync()).Single(l => l.Id == first.Id);
        var route = $"{PriceLists}/{first.Id}";
        (await CodeAsync("PUT", route, HttpStatusCode.BadRequest, List("Uno", true, isActive: false, rowVersion: current.RowVersion)))
            .ShouldBe("catalog.price_list.default_must_be_active");
        (await DefaultsAsync()).ShouldBe([second.Id, dollars.Id], ignoreOrder: true, "Un cambio rechazado no le quita el sitio a la otra.");

        await OkAsync<CatalogPriceListResponse>("PUT", route, List("Uno", true, rowVersion: current.RowVersion));
        (await DefaultsAsync()).ShouldBe([first.Id, dollars.Id], ignoreOrder: true);

        (await CodeAsync("POST", PriceLists, HttpStatusCode.Conflict, List("Uno", currency: "COP"))).ShouldBe("catalog.price_list.name_taken");
        (await CodeAsync("POST", PriceLists, HttpStatusCode.BadRequest, List("Euros", currency: "EUR")))
            .ShouldBe("catalog.price_list.currency_not_enabled");
    }

    [Fact]
    public async Task Simultaneous_prices_for_the_same_dates_leave_only_one()
    {
        var product = await CreateProductAsync("A", "Aceite");
        var list = await CreateListAsync("General", isDefault: true);

        var responses = await Task.WhenAll(Enumerable.Range(1, 6).Select(i =>
            SendAsync("POST", Prices, Price(list.Id, product.Id, $"{i}", "2026-01-01"))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(5);
    }

    [Fact]
    public async Task The_list_tells_which_products_track_lots()
    {
        await CreateProductAsync("LOTE1", "Con lotes", tracksLots: true);
        await CreateProductAsync("LOTE2", "Sin lotes");

        var found = await SearchAsync("q=LOTE");

        found.Select(p => (p.Sku, p.TracksLots)).ShouldBe([("LOTE1", true), ("LOTE2", false)], ignoreOrder: true);
    }

    [Fact]
    public async Task Lots_cannot_be_turned_off_while_there_is_stock()
    {
        var product = await CreateProductAsync("YOG", "Yogur", tracksLots: true);
        var variant = await CreateVariantAsync(product.Id, "YOG-F", ("Sabor", "Fresa"));
        var route = $"{Products}/{product.Id}";
        _stock.Products.Add(variant.Id);

        (await CodeAsync("PUT", route, HttpStatusCode.Conflict, Update("YOG", "Yogur", product.RowVersion)))
            .ShouldBe("catalog.product.tracking_has_stock", "Las existencias son de la variante.");
        var renamed = await OkAsync<ProductResponse>("PUT", route, Update("YOG", "Yogur griego", product.RowVersion, tracksLots: true));

        _stock.Products.Clear();
        await OkAsync<ProductResponse>("PUT", route, Update("YOG", "Yogur griego", renamed.RowVersion));
        var detail = await GetAsync<ProductDetailResponse>(route);
        detail.Product.TracksLots.ShouldBeFalse();
        (detail.Variants.Single().TracksLots, detail.Variants.Single().Name).ShouldBe((false, "Yogur griego Fresa"), "Se copia a las variantes.");
    }

    [Fact]
    public async Task Quantities_are_converted_to_the_base_unit_for_other_modules()
    {
        var soap = await CreateProductAsync("JAB", "Jabón");
        await SaveUnitAsync(soap.Id, "box", 12);
        var cheese = await CreateProductAsync("QUE", "Queso", unit: "kg", isWeighable: true);
        await SaveUnitAsync(cheese.Id, "g", null);

        (await ApiAsync((api, ct) => api.ToBaseQuantityAsync(soap.Id, 1, "box", ct))).Value.ShouldBe(12);
        (await ApiAsync((api, ct) => api.ToBaseQuantityAsync(soap.Id, 0.3m, "box", ct))).Error.Code
            .ShouldBe("catalog.uom.quantity_not_convertible");
        (await ApiAsync((api, ct) => api.ToBaseQuantityAsync(cheese.Id, 0.5m, "kg", ct))).Value.ShouldBe(0.5m);
        (await ApiAsync((api, ct) => api.ToBaseQuantityAsync(cheese.Id, 500, "g", ct))).Value.ShouldBe(0.5m);
        (await ApiAsync((api, ct) => api.ToBaseQuantityAsync(soap.Id, 1, "kg", ct))).Error.Code.ShouldBe("catalog.product_uom.not_in_product");
        var dto = (await ApiAsync((api, ct) => api.FindAsync(cheese.Id, ct)))!;
        (dto.IsWeighable, dto.BaseUnit, dto.HasVariants, dto.IsActive).ShouldBe((true, "kg", false, true));
    }

    [Fact]
    public async Task Other_modules_read_and_convert_several_products_at_once()
    {
        var shirt = await CreateProductAsync("CAM", "Camisa", tracksLots: true);
        await SaveUnitAsync(shirt.Id, "dozen", null);
        var red = await CreateVariantAsync(shirt.Id, "CAM-R", ("Color", "Rojo"));
        var cheese = await CreateProductAsync("QUE2", "Queso", unit: "kg");
        var missing = Guid.CreateVersion7();

        var found = await ApiAsync((api, ct) => api.FindManyAsync([shirt.Id, red.Id, cheese.Id, missing], ct));
        found.Keys.ShouldBe([shirt.Id, red.Id, cheese.Id], ignoreOrder: true);
        (found[shirt.Id].HasVariants, found[red.Id].HasVariants, found[red.Id].TracksLots).ShouldBe((true, false, true));

        var converted = await ApiAsync((api, ct) => api.ToBaseQuantitiesAsync(
            [
                new ProductQuantity(red.Id, 2, "dozen"), new ProductQuantity(missing, 1, "unit"),
                new ProductQuantity(cheese.Id, 1.5m, "kg"), new ProductQuantity(cheese.Id, 1, "dozen"),
            ],
            ct));
        converted[0].Value.ShouldBe(24, "Las unidades de una variante son las de su producto.");
        converted[1].Error.Code.ShouldBe(ProductNotFound);
        converted[2].Value.ShouldBe(1.5m);
        converted[3].Error.Code.ShouldBe("catalog.product_uom.not_in_product");

        var tracking = await _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId,
            async (services, ct) =>
            {
                await using var transaction = await services.GetRequiredService<ITenantConnectionFactory>().BeginTransactionAsync(ct);
                return await services.GetRequiredService<ICatalogProductsApi>()
                    .ReadStockTrackingAsync([shirt.Id, red.Id, missing], transaction.Transaction, ct);
            },
            Ct);
        tracking.Count.ShouldBe(2);
        tracking[shirt.Id].ShouldBe(found[shirt.Id].Tracking);
        tracking[red.Id].ShouldBe(new StockTracking(true, false, false, false));
    }

    [Fact]
    public async Task A_barcode_identifies_a_product_and_a_unit()
    {
        var soap = await CreateProductAsync("JAB", "Jabón");
        await SaveUnitAsync(soap.Id, "box", 12);
        var route = $"{Products}/{soap.Id}/barcodes";
        var unit = await OkAsync<BarcodeResponse>("POST", route, new { code = " 7701234567897 ", unit = "unit" });
        unit.Code.ShouldBe("7701234567897");
        await OkAsync<BarcodeResponse>("POST", route, new { code = "17701234567894", unit = "box" });

        var match = await GetAsync<BarcodeMatchResponse>(Products + "/by-barcode?code=17701234567894");
        (match.ProductId, match.Unit).ShouldBe((soap.Id, "box"));
        (await SearchAsync("search=17701234567894")).Single().Id.ShouldBe(soap.Id);

        var other = $"{Products}/{(await CreateProductAsync("CRE", "Crema")).Id}/barcodes";
        (await CodeAsync("POST", other, HttpStatusCode.Conflict, new { code = "7701234567897", unit = "unit" })).ShouldBe("catalog.barcode.taken");
        (await CodeAsync("POST", other, HttpStatusCode.BadRequest, new { code = "1", unit = "box" })).ShouldBe("catalog.product_uom.not_in_product");
        (await CodeAsync("POST", other, HttpStatusCode.BadRequest, new { code = "77 01", unit = "unit" })).ShouldBe("catalog.barcode.invalid");

        // Al quitarlo queda libre.
        await DeleteAsync($"{route}/{unit.Id}");
        (await CodeAsync("GET", Products + "/by-barcode?code=7701234567897", HttpStatusCode.NotFound)).ShouldBe("catalog.barcode.not_found");
        await OkAsync<BarcodeResponse>("POST", other, new { code = "7701234567897", unit = "unit" });
    }

    [Fact]
    public async Task A_kit_has_components_that_are_neither_kits_nor_groups_of_variants()
    {
        var kit = await CreateProductAsync("KIT", "Combo aseo", "kit");
        var soap = await CreateProductAsync("JAB", "Jabón");
        await SaveUnitAsync(soap.Id, "box", 12);
        var route = $"{Products}/{kit.Id}/components/";
        var one = new { quantity = "1", unit = "unit" };

        var added = await OkAsync<KitComponentResponse>("PUT", route + soap.Id, new { quantity = "0.5", unit = "box" });
        (added.Name, added.Quantity).ShouldBe(("Jabón", 0.5m));
        (await CodeAsync("PUT", route + soap.Id, HttpStatusCode.Conflict, one)).ShouldBe(Stale, "Ya lo llevaba.");
        (await CodeAsync("PUT", route + soap.Id, HttpStatusCode.BadRequest, new { quantity = "0.3", unit = "box", rowVersion = added.RowVersion }))
            .ShouldBe("catalog.uom.quantity_not_convertible");
        await OkAsync<KitComponentResponse>("PUT", route + soap.Id, new { quantity = "3", unit = "unit", rowVersion = added.RowVersion });

        (await CodeAsync("PUT", route + kit.Id, HttpStatusCode.BadRequest, one)).ShouldBe("catalog.kit.component_invalid");
        (await CodeAsync("PUT", $"{Products}/{soap.Id}/components/{kit.Id}", HttpStatusCode.BadRequest, one)).ShouldBe("catalog.kit.not_a_kit");
        (await CodeAsync("POST", $"{Products}/{soap.Id}/variants", HttpStatusCode.Conflict, Variant("JAB-A", ("Aroma", "Avena"))))
            .ShouldBe("catalog.variant.product_in_kit");
        var shirt = await CreateProductAsync("CAM", "Camisa");
        var variant = await CreateVariantAsync(shirt.Id, "CAM-M", ("Talla", "M"));
        (await CodeAsync("PUT", route + shirt.Id, HttpStatusCode.BadRequest, one)).ShouldBe("catalog.kit.component_invalid");
        await OkAsync<KitComponentResponse>("PUT", route + variant.Id, one);

        await DeleteAsync(route + variant.Id);
        (await GetAsync<ProductDetailResponse>($"{Products}/{kit.Id}")).Components.Single().Quantity.ShouldBe(3);
    }

    [Fact]
    public async Task Variants_are_unique_and_only_start_without_stock()
    {
        var shirt = await CreateProductAsync("CAM", "Camisa");
        var route = $"{Products}/{shirt.Id}/variants";
        _stock.Products.Add(shirt.Id);
        (await CodeAsync("POST", route, HttpStatusCode.Conflict, Variant("CAM-M", ("Talla", "M")))).ShouldBe("catalog.variant.product_has_stock");
        _stock.Products.Clear();

        var medium = await CreateVariantAsync(shirt.Id, "CAM-M", ("Talla", "M"));
        (await CodeAsync("POST", route, HttpStatusCode.Conflict, Variant("CAM", ("Talla", "L")))).ShouldBe("catalog.product.sku_taken");
        (await CodeAsync("POST", route, HttpStatusCode.Conflict, Variant("CAM-M2", ("Talla", "m")))).ShouldBe("catalog.variant.combination_taken");
        (await CodeAsync("PUT", $"{Products}/{medium.Id}", HttpStatusCode.Conflict, Update("X", "X", medium.RowVersion)))
            .ShouldBe("catalog.product.inherited_from_parent");
        var changed = await OkAsync<ProductResponse>("PUT", $"{route}/{medium.Id}", Variant("CAM-MED", medium.RowVersion, ("Talla", "Mediana")));
        (changed.Sku, changed.Name).ShouldBe(("CAM-MED", "Camisa Mediana"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => SendAsync("POST", route, Variant($"CAM-L{i}", ("Talla", "L")))));
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1, "Seis a la vez con la misma talla: una sola.");
    }

    [Fact]
    public async Task Products_are_searched_by_words_without_accents_and_filtered()
    {
        var category = await OkAsync<CategoryResponse>("POST", Categories, new { name = "Aseo", isActive = true });
        (await CodeAsync("POST", Categories, HttpStatusCode.Conflict, new { name = "Aseo", isActive = true })).ShouldBe("catalog.category.name_taken");
        await CreateProductAsync("JAB-01", "Jabón líquido", categoryId: category.Id);
        await CreateProductAsync("SRV", "Instalación", "service");

        (await SearchAsync("search=LIQUIDO jab")).Single().Sku.ShouldBe("JAB-01");
        (await SearchAsync("search=b-0")).Single().Sku.ShouldBe("JAB-01");
        (await SearchAsync("search=%25")).ShouldBeEmpty("Un comodín es un carácter más.");
        (await SearchAsync("type=service")).Single().Name.ShouldBe("Instalación");
        (await SearchAsync($"categoryId={category.Id}")).Single().Name.ShouldBe("Jabón líquido");
        (await SearchAsync("isActive=false")).ShouldBeEmpty();
        (await CodeAsync("GET", Products + "?type=ghost", HttpStatusCode.BadRequest)).ShouldBe("request.invalid");

        var first = await GetAsync<CursorPage<ProductListItemResponse>>(Products + "?limit=1");
        var second = await GetAsync<CursorPage<ProductListItemResponse>>($"{Products}?limit=1&cursor={first.NextCursor}");
        (first.Items.Single().Sku, second.Items.Single().Sku, second.NextCursor).ShouldBe(("SRV", "JAB-01", null));
    }

    [Fact]
    public async Task The_price_list_is_paged_by_cursor_without_skipping_scales()
    {
        var product = await CreateProductAsync("A", "Aceite");
        var list = await CreateListAsync("General", isDefault: true);
        foreach (var min in new[] { "0", "10", "100" })
        {
            await RegisterAsync(list.Id, product.Id, "1", "2026-01-01", min: min);
        }

        var seen = new List<decimal>();
        string? cursor = null;
        do
        {
            var page = await GetAsync<CursorPage<PriceRowResponse>>($"{Prices}?limit=1&search=aceite&cursor={cursor}");
            seen.AddRange(page.Items.Select(i => i.Price.MinQuantity));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        seen.ShouldBe([0, 10, 100]);
    }

    [Fact]
    public async Task The_tenant_adds_its_own_units_to_the_standard_ones()
    {
        var created = await OkAsync<UnitResponse>(
            "POST", Uoms, new { code = "caja_24", name = "Caja de 24", category = "unit", factor = 24, decimals = 0 });
        foreach (var code in new[] { "kg", "caja_24" })
        {
            (await CodeAsync("POST", Uoms, HttpStatusCode.Conflict, new { code, name = "Otra", category = "unit", factor = 1, decimals = 0 }))
                .ShouldBe("catalog.uom.code_taken");
        }

        var product = await CreateProductAsync("A", "Agua");
        (await SaveUnitAsync(product.Id, "caja_24", null)).Factor.ShouldBe(24, "La equivalencia con la unidad es fija.");

        await OkAsync<UnitResponse>("PUT", $"{Uoms}/{created.Id}", new { name = "Caja x24", isActive = false, rowVersion = created.RowVersion });
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, New("B", "Bebida", unit: "caja_24"))).ShouldBe("catalog.uom.unknown");
        var units = (await GetAsync<UnitsResponse>(Uoms)).Items;
        (units.Single(u => u.Code == "caja_24").Name, units.Single(u => u.Code == "dozen").Name).ShouldBe(("Caja x24", "Docena"));
    }

    [Fact]
    public async Task References_of_a_product_must_exist()
    {
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, New("A", "A", unit: "ghost"))).ShouldBe("catalog.uom.unknown");
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, New("A", "A", taxCategory: "ghost.x")))
            .ShouldBe("catalog.product.tax_category_unknown");
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, New("A", "A", categoryId: Guid.NewGuid())))
            .ShouldBe("catalog.product.category_not_found");
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, New("A", "A", "ghost"))).ShouldBe("validation.failed");
        var categories = await GetAsync<TaxCategoriesResponse>(CatalogEndpoints.RoutePrefix + "/tax-categories");
        categories.Items.Single(c => c.Key == "sample.general").Name.ShouldBe("General (ejemplo)");
        categories.WithholdingItems.Select(c => c.Name).ShouldContain("Compras generales (ejemplo)");
        categories.WithholdingItems.Select(c => c.Key).ShouldContain("co.goods", "También los de los paquetes de país instalados.");

        var created = await CreateProductAsync("A", "A", taxCategory: "sample.general");
        created.TaxCategory.ShouldBe("sample.general");
        (await CodeAsync("POST", Products, HttpStatusCode.Conflict, New("A", "Otro"))).ShouldBe("catalog.product.sku_taken");
        await OkAsync<ProductResponse>("PUT", $"{Products}/{created.Id}", Update("A", "B", created.RowVersion));
        (await CodeAsync("PUT", $"{Products}/{created.Id}", HttpStatusCode.Conflict, Update("A", "C", created.RowVersion))).ShouldBe(Stale);
    }

    [Fact]
    public async Task The_withholding_category_must_exist_and_reaches_the_variants_and_the_other_modules()
    {
        object Body(string? withholdingCategory) => new { type = "stockable", baseUnit = "unit", sku = "R", name = "R", withholdingCategory };
        (await CodeAsync("POST", Products, HttpStatusCode.BadRequest, Body("ghost.x"))).ShouldBe("catalog.product.withholding_category_unknown");

        var created = await OkAsync<ProductResponse>("POST", Products, Body("sample.general"), HttpStatusCode.Created);
        (created.TaxCategory, created.WithholdingCategory).ShouldBe((null, "sample.general"));
        var variant = await CreateVariantAsync(created.Id, "R-M", ("Talla", "M"));

        (await ApiAsync((api, ct) => api.FindManyAsync([created.Id, variant.Id], ct))).Values.ShouldAllBe(p => p.WithholdingCategory == "sample.general");
    }

    [Fact]
    public async Task Without_permission_nothing_can_be_read_nor_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        await AllDeniedAsync(member, EveryEndpoint());

        // Leer no es escribir, y mantener productos no es fijar ni ver precios.
        using var reader = await MemberAsync(CatalogPermissions.ProductsRead, CatalogPermissions.PricesRead);
        await AllDeniedAsync(reader, EveryEndpoint().Where(e => e.Method != "GET"));
        using var editor = await MemberAsync(CatalogPermissions.ProductsRead, CatalogPermissions.ProductsWrite);
        await AllDeniedAsync(editor, EveryEndpoint().Where(e => e.Route.Contains("/price", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_changes_anything()
    {
        var product = await CreateProductAsync("A", "Aceite");
        var kit = await CreateProductAsync("K", "Combo", "kit");
        var variant = await CreateVariantAsync((await CreateProductAsync("CAM", "Camisa")).Id, "CAM-M", ("Talla", "M"));
        var barcode = await OkAsync<BarcodeResponse>("POST", $"{Products}/{product.Id}/barcodes", new { code = "770", unit = "unit" });
        var category = await OkAsync<CategoryResponse>("POST", Categories, new { name = "Aseo", isActive = true });
        var unit = await OkAsync<UnitResponse>("POST", Uoms, new { code = "tira", name = "Tira", category = "unit", decimals = 0 });
        var list = await CreateListAsync("General", isDefault: true);
        var price = await RegisterAsync(list.Id, product.Id, "1000", "2026-01-01");
        using var intruder = _api.ClientFor(await CreateAdministratorAsync());

        (string Method, string Route, object? Body, string Code)[] attempts =
        [
            .. OfOneProduct(product.Id, barcode.Id).Concat(OfOneProduct(variant.ParentId!.Value, variant.Id)).Concat(OfOneProduct(kit.Id, product.Id))
                .Select(e => (
                    e.Method, e.Route, e.Body,
                    e.Method == "DELETE" && e.Route.Contains("/barcodes/", StringComparison.Ordinal) ? "catalog.barcode.not_found" : ProductNotFound)),
            ("GET", Products + "/by-barcode?code=770", null, "catalog.barcode.not_found"),
            ("PUT", $"{Uoms}/{unit.Id}", new { name = "X", isActive = true, rowVersion = unit.RowVersion }, "catalog.uom.not_found"),
            ("PUT", $"{Categories}/{category.Id}", new { name = "X", isActive = true, rowVersion = category.RowVersion }, "catalog.category.not_found"),
            ("PUT", $"{PriceLists}/{list.Id}", List("X", rowVersion: list.RowVersion), "catalog.price_list.not_found"),
            ("POST", Prices, Price(list.Id, product.Id, "1", "2026-01-01"), "catalog.price_list.not_found"),
            ("PUT", $"{Prices}/{price.Id}", new { validTo = "2026-12-31", rowVersion = price.RowVersion }, "catalog.price.line_not_found"),
            ("DELETE", $"{Prices}/{price.Id}", null, "catalog.price.line_not_found"),
            ("GET", ResolveRoute(product.Id), null, ProductNotFound),
        ];
        foreach (var (method, route, body, code) in attempts)
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(intruder, method, route, body), HttpStatusCode.NotFound, code);
        }

        (await intruder.GetFromJsonAsync<CursorPage<ProductListItemResponse>>(Products, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<CursorPage<PriceRowResponse>>(Prices, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<PriceListsResponse>(PriceLists, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<CategoriesResponse>(Categories, Ct))!.Items.ShouldBeEmpty();
        (await intruder.GetFromJsonAsync<UnitsResponse>(Uoms, Ct))!.Items.ShouldAllBe(u => u.Id == null);

        // El SKU está libre en el otro tenant, pero no puede usar la categoría ni el producto ajenos.
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "POST", Products, New("A", "Aceite", categoryId: category.Id)),
            HttpStatusCode.BadRequest,
            "catalog.product.category_not_found");
        using var created = await AccessTestData.SendAsync(intruder, "POST", Products, New("A", "Combo", "kit"));
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var own = (await created.Content.ReadFromJsonAsync<ProductResponse>(Ct))!;
        await AccessTestData.ShouldFailAsync(
            await AccessTestData.SendAsync(intruder, "PUT", $"{Products}/{own.Id}/components/{product.Id}", new { quantity = "1", unit = "unit" }),
            HttpStatusCode.BadRequest,
            "catalog.kit.component_invalid");
        (await GetAsync<ProductDetailResponse>($"{Products}/{product.Id}")).Product.RowVersion.ShouldBe(product.RowVersion);
    }

    private static async Task AllDeniedAsync(HttpClient client, IEnumerable<(string Method, string Route, object? Body)> endpoints)
    {
        foreach (var (method, route, body) in endpoints)
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(client, method, route, body), HttpStatusCode.Forbidden, Denied);
        }
    }

    private static IEnumerable<(string Method, string Route, object? Body)> EveryEndpoint() =>
    [
        ("GET", Uoms, null),
        ("POST", Uoms, new { code = "x", name = "X", category = "unit", decimals = 0 }),
        ("PUT", $"{Uoms}/{Guid.NewGuid()}", new { name = "X", isActive = true }),
        ("GET", Categories, null),
        ("POST", Categories, new { name = "X", isActive = true }),
        ("PUT", $"{Categories}/{Guid.NewGuid()}", new { name = "X", isActive = true }),
        ("GET", CatalogEndpoints.RoutePrefix + "/tax-categories", null),
        ("GET", Products, null),
        ("GET", Products + "/by-barcode?code=1", null),
        ("POST", Products, New("X", "X")),
        .. OfOneProduct(Guid.NewGuid(), Guid.NewGuid()),
        ("GET", PriceLists, null),
        ("POST", PriceLists, List("X", currency: "COP")),
        ("PUT", $"{PriceLists}/{Guid.NewGuid()}", List("X")),
        ("GET", Prices, null),
        ("GET", ResolveRoute(Guid.NewGuid()), null),
        ("POST", Prices, Price(Guid.NewGuid(), Guid.NewGuid(), "1", "2026-01-01")),
        ("PUT", $"{Prices}/{Guid.NewGuid()}", new { validTo = "2026-01-01" }),
        ("DELETE", $"{Prices}/{Guid.NewGuid()}", null),
    ];

    private static IEnumerable<(string Method, string Route, object? Body)> OfOneProduct(Guid product, Guid child)
    {
        var route = $"{Products}/{product}";
        return
        [
            ("GET", route, null),
            ("PUT", route, Update("X", "X", 1)),
            ("PUT", route + "/uoms/box", Unit(12, 1)),
            ("POST", route + "/barcodes", new { code = "1", unit = "unit" }),
            ("DELETE", $"{route}/barcodes/{child}", null),
            ("POST", route + "/variants", Variant("X", ("Talla", "M"))),
            ("PUT", $"{route}/variants/{child}", Variant("X", 1, ("Talla", "M"))),
            ("PUT", $"{route}/components/{child}", new { quantity = "1", unit = "unit", rowVersion = 1 }),
            ("DELETE", $"{route}/components/{child}", null),
        ];
    }

    private static object New(
        string sku, string name, string type = "stockable", string unit = "unit", Guid? categoryId = null, bool tracksLots = false,
        bool isWeighable = false, string? taxCategory = null) =>
        new { type, baseUnit = unit, sku, name, categoryId, tracksLots, isWeighable, taxCategory };

    private static object Update(string sku, string name, uint rowVersion, bool tracksLots = false) => new
    {
        sku,
        name,
        tracksLots,
        tracksSerials = false,
        tracksExpiry = false,
        isWeighable = false,
        costingMethod = "average",
        isActive = true,
        rowVersion,
    };

    private static object Unit(decimal? factor, uint? rowVersion = null) =>
        new { factor, forPurchase = true, forSale = true, forStock = false, isActive = true, rowVersion };

    private static object Variant(string sku, params (string Name, string Value)[] attributes) => Variant(sku, null, attributes);

    private static object Variant(string sku, uint? rowVersion, params (string Name, string Value)[] attributes) =>
        new { sku, attributes = attributes.Select(a => new { name = a.Name, value = a.Value }), isActive = true, rowVersion };

    private static object List(
        string name, bool isDefault = false, string? currency = null, bool includesTax = false, bool isActive = true, uint? rowVersion = null) =>
        new { name, currency, pricesIncludeTax = includesTax, isDefault, isActive, rowVersion };

    private static object Price(Guid list, Guid product, string price, string from, string? to = null, string unit = "unit", string? min = null) =>
        new { priceListId = list, productId = product, unit, minQuantity = min, price, validFrom = from, validTo = to };

    private static string ResolveRoute(Guid product, string sale = OneUnit, string currency = "COP", string date = "2026-05-01") =>
        $"{Prices}/resolve?productId={product}&currency={currency}&date={date}&{sale}";

    private async Task<TestUser> CreateAdministratorAsync() =>
        await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);

    private async Task<HttpClient> MemberAsync(params string[] permissions)
    {
        var member = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        var role = await AccessTestData.CreateRoleAsync(_client, $"Rol {Guid.NewGuid():N}", permissions);
        await AccessTestData.AssignAsync(_client, member.Id, role.Id);
        return _api.ClientFor(member);
    }

    private Task<T> ApiAsync<T>(Func<ICatalogProductsApi, CancellationToken, Task<T>> call) =>
        _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId, (services, ct) => call(services.GetRequiredService<ICatalogProductsApi>(), ct), Ct);

    private Task<IReadOnlyList<Erp.SharedKernel.Results.Result<ResolvedPrice>>> ResolveManyAsync(IReadOnlyList<PriceRequest> requests) =>
        _api.Services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            _admin.TenantId, (services, ct) => services.GetRequiredService<IPriceResolver>().ResolveManyAsync(requests, ct), Ct);

    private Task<ProductResponse> CreateProductAsync(
        string sku, string name, string type = "stockable", string unit = "unit", Guid? categoryId = null, bool tracksLots = false,
        bool isWeighable = false, string? taxCategory = null) =>
        OkAsync<ProductResponse>(
            "POST", Products, New(sku, name, type, unit, categoryId, tracksLots, isWeighable, taxCategory), HttpStatusCode.Created);

    private Task<ProductUnitResponse> SaveUnitAsync(Guid product, string unit, decimal? factor) =>
        OkAsync<ProductUnitResponse>("PUT", $"{Products}/{product}/uoms/{unit}", Unit(factor));

    private Task<ProductResponse> CreateVariantAsync(Guid product, string sku, params (string Name, string Value)[] attributes) =>
        OkAsync<ProductResponse>("POST", $"{Products}/{product}/variants", Variant(sku, attributes));

    private Task<CatalogPriceListResponse> CreateListAsync(string name, string currency = "COP", bool isDefault = false, bool includesTax = false) =>
        OkAsync<CatalogPriceListResponse>("POST", PriceLists, List(name, isDefault, currency, includesTax));

    private Task<PriceResponse> RegisterAsync(
        Guid list, Guid product, string price, string from, string? to = null, string unit = "unit", string? min = null) =>
        OkAsync<PriceResponse>("POST", Prices, Price(list, product, price, from, to, unit, min));

    private Task<ResolvedPriceResponse> ResolveAsync(
        Guid product, string sale = OneUnit, string currency = "COP", string date = "2026-05-01") =>
        GetAsync<ResolvedPriceResponse>(ResolveRoute(product, sale, currency, date));

    private Task<string> ResolveErrorAsync(Guid product, string date, string currency = "COP") =>
        CodeAsync("GET", ResolveRoute(product, currency: currency, date: date), HttpStatusCode.NotFound);

    private async Task<IReadOnlyList<CatalogPriceListResponse>> ListsAsync() => (await GetAsync<PriceListsResponse>(PriceLists)).Items;

    private async Task<IEnumerable<Guid>> DefaultsAsync() => (await ListsAsync()).Where(l => l.IsDefault).Select(l => l.Id);

    private async Task<IReadOnlyList<ProductListItemResponse>> SearchAsync(string query) =>
        (await GetAsync<CursorPage<ProductListItemResponse>>($"{Products}?{query}")).Items;

    private Task<HttpResponseMessage> SendAsync(string method, string route, object? body = null) =>
        AccessTestData.SendAsync(_client, method, route, body);

    private Task<T> GetAsync<T>(string route) => OkAsync<T>("GET", route);

    private async Task DeleteAsync(string route)
    {
        using var response = await SendAsync("DELETE", route);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<T> OkAsync<T>(string method, string route, object? body = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        using var response = await SendAsync(method, route, body);
        response.StatusCode.ShouldBe(status, $"{method} {route}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body = null)
    {
        using var response = await SendAsync(method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, $"{method} {route}: {text}");
        return JsonSerializer.Deserialize<JsonElement>(text).GetProperty("code").GetString()!;
    }

    private sealed class FakeStock : IProductStock
    {
        public HashSet<Guid> Products { get; } = [];

        public Task<bool> HasStockAsync(
            IReadOnlyCollection<Guid> productIds, DbTransaction transaction, CancellationToken cancellationToken) =>
            Task.FromResult(productIds.Any(Products.Contains));
    }
}
