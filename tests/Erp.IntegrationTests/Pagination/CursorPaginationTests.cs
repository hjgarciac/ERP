using Erp.BuildingBlocks.Pagination;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Pagination;

/// <summary>Paginación por cursor contra PostgreSQL: mismo orden y mismo cursor con EF Core y con Dapper.</summary>
public sealed class CursorPaginationTests(PostgresFixture fixture)
{
    // Direcciones mezcladas y nombres repetidos: el id desempata.
    private static readonly Keyset<Product> EfOrder = Keyset.For<Product>().Descending(p => p.Name).Unique(p => p.Id);
    private static readonly Keyset<ProductRow> SqlOrder = Keyset.For<ProductRow>().Descending(p => p.Name).Unique(p => p.Id);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ef_core_pages_cover_every_row_once_in_order_even_with_ties()
    {
        var (tenant, expected) = await SeedAsync();

        (await ReadAllAsync(page => EfPageAsync(tenant, page))).ShouldBe(expected);
    }

    [Fact]
    public async Task Dapper_pages_cover_every_row_once_in_the_same_order_as_ef_core()
    {
        var (tenant, expected) = await SeedAsync();

        (await ReadAllAsync(page => SqlPageAsync(tenant, page))).ShouldBe(expected);
    }

    [Fact]
    public async Task Cursor_from_ef_core_continues_the_list_in_dapper()
    {
        var (tenant, expected) = await SeedAsync();

        var first = await EfPageAsync(tenant, new PageRequest(Limit: 3));
        var second = await SqlPageAsync(tenant, new PageRequest(first.NextCursor, 3));

        first.Items.Concat(second.Items).ShouldBe(expected.Take(6));
    }

    [Fact]
    public async Task Rows_inserted_before_the_cursor_do_not_repeat_or_skip_the_following_ones()
    {
        var (tenant, expected) = await SeedAsync();
        var first = await EfPageAsync(tenant, new PageRequest(Limit: 3));

        await AddAsync(tenant, "Z primero"); // Con OFFSET desplazaría la segunda página.

        var second = await EfPageAsync(tenant, new PageRequest(first.NextCursor, 3));
        second.Items.ShouldBe(expected.Skip(3).Take(3));
    }

    [Fact]
    public async Task Last_page_has_no_cursor_and_the_limit_is_exact()
    {
        var (tenant, expected) = await SeedAsync();

        var all = await EfPageAsync(tenant, new PageRequest(Limit: expected.Count));

        all.Items.Count.ShouldBe(expected.Count);
        all.HasMore.ShouldBeFalse();
    }

    [Theory]
    [InlineData("no-es-un-cursor")]
    [InlineData("W10")]
    [InlineData("WyJkZWFkYmVlZiIsIkEiLCIwMDAwIl0")]
    public async Task Tampered_cursor_is_a_client_error(string cursor)
    {
        var error = await Should.ThrowAsync<DomainException>(() => EfPageAsync(Guid.CreateVersion7(), new PageRequest(cursor)));

        error.Error.ShouldBe(PaginationErrors.CursorInvalid);
    }

    [Fact]
    public async Task Cursor_of_another_order_is_rejected()
    {
        var (tenant, _) = await SeedAsync();
        var first = await EfPageAsync(tenant, new PageRequest(Limit: 3));
        var ascending = Keyset.For<Product>().Ascending(p => p.Name).Unique(p => p.Id);
        await using var scope = fixture.CreateScope(tenant);
        var products = scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products;

        var error = await Should.ThrowAsync<DomainException>(() =>
            products.ToCursorPageAsync(ascending, new PageRequest(first.NextCursor), Ct));

        error.Error.ShouldBe(PaginationErrors.CursorInvalid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(PageRequest.MaxLimit + 1)]
    public async Task Limit_out_of_range_is_a_client_error(int limit)
    {
        var error = await Should.ThrowAsync<DomainException>(() => SqlPageAsync(Guid.CreateVersion7(), new PageRequest(Limit: limit)));

        error.Error.Code.ShouldBe(PaginationErrors.LimitInvalid.Code);
    }

    private static async Task<List<Guid>> ReadAllAsync(Func<PageRequest, Task<CursorPage<Guid>>> read)
    {
        var ids = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await read(new PageRequest(cursor, 2));
            page.Items.Count.ShouldBeInRange(1, 2);
            ids.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null && ids.Count < 100);
        return ids;
    }

    private async Task<CursorPage<Guid>> EfPageAsync(Guid tenant, PageRequest page)
    {
        await using var scope = fixture.CreateScope(tenant);
        var products = scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products.AsNoTracking();
        return (await products.ToCursorPageAsync(EfOrder, page, Ct)).Map(p => p.Id);
    }

    private async Task<CursorPage<Guid>> SqlPageAsync(Guid tenant, PageRequest page)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        var rows = await connection.QueryCursorPageAsync(
            SqlOrder,
            page,
            k => $"SELECT id, name FROM catalog.products WHERE tenant_id = @tenant AND {k.Where} ORDER BY {k.OrderBy} LIMIT {k.Limit}",
            new { tenant },
            transaction: null,
            Ct);
        return rows.Map(p => p.Id);
    }

    private async Task<(Guid Tenant, List<Guid> Expected)> SeedAsync()
    {
        var tenant = Guid.CreateVersion7();
        var products = new List<Product>();
        foreach (var name in new[] { "A", "B", "B", "B", "C", "D", "D" })
        {
            products.Add(await AddAsync(tenant, name));
        }

        return (tenant, [.. products.OrderByDescending(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id.ToString(), StringComparer.Ordinal).Select(p => p.Id)]);
    }

    private async Task<Product> AddAsync(Guid tenant, string name)
    {
        await using var scope = fixture.CreateScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var product = CatalogTestData.NewProduct(name: name);
        db.Products.Add(product);
        await db.SaveChangesAsync(Ct);
        return product;
    }

    private sealed record ProductRow(Guid Id, string Name);
}
