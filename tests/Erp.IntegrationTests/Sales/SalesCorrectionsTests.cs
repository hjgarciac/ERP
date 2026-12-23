using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Taxes;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Inventory;
using Erp.IntegrationTests.Organization;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Platform.Endpoints;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Contracts;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Sales;
using Erp.Modules.Sales.Contracts;
using Erp.Modules.Sales.Endpoints;
using Erp.Rules;
using Erp.Rules.Conditions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Erp.IntegrationTests.Inventory.InventoryScenario;

namespace Erp.IntegrationTests.Sales;

/// <summary>
/// Notas crédito y débito, devoluciones y anulaciones (sección 10 del plan: devoluciones parciales y anulación frente a nota
/// crédito) con Erp.Api, inventario, reglas y catálogo reales sobre PostgreSQL. Los pagos aplicados se simulan: cartera llega
/// en P23.
/// </summary>
public sealed class SalesCorrectionsTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Route = SalesEndpoints.RoutePrefix;

    private readonly FakeInvoicePayments _payments = new();
    private IdentityApiFactory _api = null!;
    private TestUser _admin = null!;
    private HttpClient _client = null!;
    private InventoryScenario _stock = null!;
    private Guid _customer;
    private Guid _priceList;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _api = new IdentityApiFactory(fixture, configure: services =>
        {
            services.RemoveAll<IInvoicePaymentsApi>();
            services.AddSingleton<IInvoicePaymentsApi>(_payments);
        });
        _admin = await IdentityTestData.CreateUserAsync(fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true);
        _client = _api.ClientFor(_admin);
        _stock = await CreateAsync(fixture, _admin.TenantId);
        await AccessTestData.SynchronizeAsync(_api.Services);
        foreach (var (type, code) in new[]
                 {
                     (SalesDocumentTypes.Invoice, "FAC"), (SalesDocumentTypes.PosTicket, "POS"), (SalesDocumentTypes.CreditNote, "NC"), (SalesDocumentTypes.DebitNote, "ND"),
                     (SalesDocumentTypes.Return, "DEV"),
                 })
        {
            var series = NumberingSeries.Create(
                _stock.Structure.Company,
                _stock.Structure.BranchA,
                new SeriesDetails(type, code, code + "-", 1, null, null, _stock.Today.AddDays(-30), null, false, null, null, true)).Value;
            await OrganizationTestData.SaveAsync(fixture.AppServices, _stock.TenantId, series);
        }

        await IdOfAsync("PUT", "/api/v1/currencies/COP", new { rounding = "half_up", isActive = true }, idProperty: null);
        _priceList = await IdOfAsync("POST", "/api/v1/catalog/price-lists", new { name = "General", currency = "COP", pricesIncludeTax = false, isDefault = true, isActive = true });
        _customer = await IdOfAsync("POST", "/api/v1/parties", new { kind = "organization", idType = "tax_id", idNumber = "900300", legalName = "Cliente 900300", isActive = true });
        await IdOfAsync("PUT", $"/api/v1/parties/{_customer}/roles/customer", new { isActive = true, paymentTermDays = 30 }, idProperty: null);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    [Fact]
    public async Task Partial_credit_notes_add_up_to_the_invoiced_quantity_and_never_beyond_it()
    {
        var product = await ProductAsync("PARCIAL", price: "1000", stock: 20);
        var invoice = await InvoiceAsync(Line(product, "10"));
        var line = invoice.Lines.Single();

        var first = await CreditNoteAsync(invoice, (line.Id, "4", "restock"));
        (first.Header.Status, first.Header.Total, first.Correction).ShouldBe(("issued", 4000m, new CorrectionResponse(invoice.Header.Id, "Devolución", invoice.Header.Number)));
        first.Lines.Single().SourceLineId.ShouldBe(line.Id, "La nota referencia la línea de la factura.");
        (await ReturnableAsync(invoice)).ShouldBe((10m, 4m, 6m));

        var refused = await ProblemAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.Conflict, CreditNote(invoice, (line.Id, "7", "restock")));
        refused.GetProperty("code").GetString().ShouldBe("sales.credit_note.exceeds_invoiced");
        (refused.GetProperty("args").GetProperty("pending").GetDecimal(), refused.GetProperty("args").GetProperty("requested").GetDecimal()).ShouldBe((6m, 7m));

        var rest = await CreditNoteAsync(invoice, (line.Id, "6", "restock"));
        rest.Header.Total.ShouldBe(6000m);
        (await ReturnableAsync(invoice)).ShouldBe((10m, 10m, 0m));
        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.Conflict, new { invoiceId = invoice.Header.Id, reason = "Otra", disposition = "restock" }))
            .ShouldBe("sales.nothing_pending", "Una devolución total sin nada pendiente no crea una nota vacía.");
    }

    [Fact]
    public async Task Two_drafts_cannot_together_return_more_than_was_invoiced()
    {
        var product = await ProductAsync("BORRADORES", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "5"));
        var line = invoice.Lines.Single().Id;

        var one = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", CreditNote(invoice, issue: false, (line, "4", "restock")));
        var two = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", CreditNote(invoice, issue: false, (line, "4", "restock")));
        (one.Header.Status, two.Header.Status).ShouldBe(("draft", "draft"), "Los borradores no consumen lo pendiente.");

        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/{one.Header.Id}/issue", new { })).Header.Status.ShouldBe("issued");
        (await CodeAsync("POST", $"{Route}/credit-notes/{two.Header.Id}/issue", HttpStatusCode.Conflict, new { }))
            .ShouldBe("documents.link.exceeds_pending", "Al emitir se vuelve a comprobar, con la factura bloqueada.");
    }

    [Fact]
    public async Task A_credit_note_prorates_taxes_with_the_rule_version_of_the_invoice_even_after_new_rules()
    {
        var product = await ProductAsync("REGLAS", price: "1000", stock: 10);
        await PublishTaxAsync(10m);
        var invoice = await InvoiceAsync(Line(product, "4"));
        invoice.Header.TaxTotal.ShouldBe(400m);

        await PublishTaxAsync(20m);
        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "1", "restock"));

        (note.Header.NetTotal, note.Header.TaxTotal).ShouldBe((1000m, 100m), "10 % como la factura, no el 20 % vigente.");
        (await RuleSetOfAsync(note.Header.Id)).ShouldBe(await RuleSetOfAsync(invoice.Header.Id), "La nota guarda la misma versión de reglas.");

        var debit = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/debit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, reason = "Ajuste de precio", issue = true,
            lines = new[] { new { invoiceLineId = invoice.Lines.Single().Id, quantity = "2", unitPrice = "50" } },
        });
        (debit.Header.NetTotal, debit.Header.TaxTotal).ShouldBe((100m, 20m), "La nota débito es un cobro nuevo: reglas vigentes.");
    }

    [Fact]
    public async Task Partial_credit_notes_give_back_the_withholding_of_the_invoice_even_below_its_minimum_base()
    {
        var product = await ProductAsync("RETENCION", price: "1000", stock: 10);
        await PublishTaxAsync(10m, withheld: (2.5m, 3000m));
        var invoice = await InvoiceAsync(Line(product, "3"));
        invoice.Header.WithholdingTotal.ShouldBe(75m);
        await PublishTaxAsync(10m, withheld: (4m, 9000m));

        var notes = new List<SalesDocumentResponse>();
        for (var i = 0; i < 3; i++)
        {
            notes.Add(await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "1", "restock")));
        }

        notes.Select(n => n.Header.WithholdingTotal).ShouldAllBe(w => w == 25m, "Cada nota sola no llega a la base, pero la factura sí llegó.");
        (await InvoiceAsync(Line(product, "2"))).Header.WithholdingTotal.ShouldBe(0m, "Una venta nueva sí se compara con la base vigente.");
    }

    [Fact]
    public async Task The_last_partial_credit_note_takes_the_rounding_left_so_the_notes_add_up_to_the_invoice()
    {
        var product = await ProductAsync("CENTAVOS", price: "333.33", stock: 10);
        await PublishTaxAsync(19m);
        var invoice = await InvoiceAsync(Line(product, "3"));
        var line = invoice.Lines.Single().Id;
        (invoice.Header.NetTotal, invoice.Header.TaxTotal).ShouldBe((999.99m, 190m));

        var notes = new List<SalesDocumentResponse>();
        for (var i = 0; i < 3; i++)
        {
            notes.Add(await CreditNoteAsync(invoice, (line, "1", "restock")));
        }

        notes.Select(n => n.Header.TaxTotal).ShouldBe([63.33m, 63.33m, 63.34m], "Las parciales se calculan; la última lleva el residuo.");
        notes.Sum(n => n.Header.NetTotal).ShouldBe(invoice.Header.NetTotal);
        notes.Sum(n => n.Header.Total).ShouldBe(invoice.Header.Total, "La suma de las notas es la factura al centavo.");
    }

    [Fact]
    public async Task Returned_goods_come_back_at_the_cost_they_left_with_not_at_the_current_cost()
    {
        var product = await ProductAsync("COSTO", price: "5000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "6"));
        // Entra más a otro costo: el promedio actual ya no es el de la salida.
        (await _stock.MoveAsync(Receive(InventoryScenario.Line(product, _stock.A, 4) with { UnitCost = 4000 }))).IsSuccess.ShouldBeTrue();

        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "2", "restock"));
        (await OnHandAsync(product, _stock.A)).ShouldBe(8m, "La nota crédito sola no mueve existencias: las recibe la devolución.");
        (await ReceivableAsync(note)).ShouldBe((2m, 0m, 2m));

        var received = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/returns/from-credit-note", new { creditNoteId = note.Header.Id, issue = true });

        (received.Header.Status, received.Lines.Single().SourceLineId).ShouldBe(("issued", note.Lines.Single().Id), "La devolución queda vinculada a la nota crédito.");
        (await OnHandAsync(product, _stock.A)).ShouldBe(10m);
        (await _stock.ScalarAsync<decimal>(
            "SELECT unit_cost FROM inventory.stock_movement WHERE source_id = @Id AND qty_base > 0", new { received.Header.Id }))
            .ShouldBe(1000m, "Reingresa al costo con que salió en la factura.");
        (await ReceivableAsync(note)).ShouldBe((2m, 2m, 0m));
        (await CodeAsync("POST", $"{Route}/returns/from-credit-note", HttpStatusCode.Conflict, new { creditNoteId = note.Header.Id }))
            .ShouldBe("sales.nothing_pending");
    }

    [Fact]
    public async Task A_pos_ticket_sells_like_an_invoice_with_its_own_number_and_is_corrected_the_same_way()
    {
        var product = await ProductAsync("TIQUETE", price: "1000", stock: 10);

        var ticket = await SaleAsync("pos-tickets", Line(product, "4"));
        (ticket.Header.Status, ticket.Header.Number, ticket.Header.Total).ShouldBe(("issued", "POS-1", 4000m));
        (await OnHandAsync(product, _stock.A)).ShouldBe(6m, "Entrega la mercancía al emitirse.");
        (await _stock.ScalarAsync<decimal>("SELECT amount FROM receivables.open_item WHERE source_id = @Id", new { ticket.Header.Id })).ShouldBe(4000m);
        (await CodeAsync("GET", $"{Route}/invoices/{ticket.Header.Id}", HttpStatusCode.NotFound, null)).ShouldBe("sales.document.not_found", "No es una factura.");

        var note = await CreditNoteAsync(ticket, (ticket.Lines.Single().Id, "1", "restock"));
        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/returns/from-credit-note", new { creditNoteId = note.Header.Id, issue = true });
        (await OnHandAsync(product, _stock.A)).ShouldBe(7m, "La devolución encuentra lo que salió con el tiquete.");
        (await CodeAsync("POST", $"{Route}/pos-tickets/{ticket.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" }))
            .ShouldBe("sales.invoice.has_corrections");

        var other = await SaleAsync("pos-tickets", Line(product, "2"));
        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/pos-tickets/{other.Header.Id}/void", new { reason = "Error" })).Header.Status.ShouldBe("voided");
        (await OnHandAsync(product, _stock.A)).ShouldBe(7m);
    }

    [Fact]
    public async Task Each_line_chooses_restock_quarantine_or_scrap()
    {
        var restock = await ProductAsync("REINGRESO", price: "100", stock: 10);
        var quarantine = await ProductAsync("CUARENTENA", price: "100", stock: 10);
        var scrap = await ProductAsync("MERMA", price: "100", stock: 10);
        var invoice = await InvoiceAsync(Line(restock, "3"), Line(quarantine, "3"), Line(scrap, "3"));
        var lines = invoice.Lines.ToDictionary(l => l.ProductId!.Value, l => l.Id);

        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.BadRequest, CreditNote(invoice, (lines[quarantine.Id], "1", "quarantine"))))
            .ShouldBe("sales.return.quarantine_warehouse_required", "Sin almacén en la línea ni en la sucursal no hay a dónde mandarla.");
        await SetParameterAsync("sales.returns.quarantine_warehouse", _stock.B.WarehouseId.ToString(), _stock.Structure.BranchA);

        var note = await CreditNoteAsync(invoice, (lines[restock.Id], "1", "restock"), (lines[quarantine.Id], "2", "quarantine"), (lines[scrap.Id], "3", "scrap"));
        note.Lines.Select(l => (l.Disposition, l.ReturnWarehouseId)).ShouldBe(
            [("restock", _stock.A.WarehouseId), ("quarantine", _stock.B.WarehouseId), ("scrap", (Guid?)null)]);
        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/returns/from-credit-note", new { creditNoteId = note.Header.Id, issue = true });

        ((await OnHandAsync(restock, _stock.A)), (await OnHandAsync(restock, _stock.B))).ShouldBe((8m, 0m), "Vuelve a existencias donde salió.");
        ((await OnHandAsync(quarantine, _stock.A)), (await OnHandAsync(quarantine, _stock.B))).ShouldBe((7m, 2m), "Va al almacén de cuarentena.");
        ((await OnHandAsync(scrap, _stock.A)), (await OnHandAsync(scrap, _stock.B))).ShouldBe((7m, 0m), "La merma no reingresa.");
        (await _stock.ScalarAsync<decimal>(
            "SELECT sum(value) FROM sales.return_cost WHERE product_id = @Id AND disposition = 3 AND warehouse_id IS NULL", new { scrap.Id }))
            .ShouldBe(3000m, "Pero queda su valor al costo de salida, para la pérdida.");
    }

    [Fact]
    public async Task A_service_line_is_credited_without_goods_and_nothing_is_received()
    {
        var service = await _stock.CreateProductAsync("SERVICIO", type: Erp.Modules.Catalog.Contracts.Products.ProductType.Service);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = service.Id, unit = "unit", price = "2000", validFrom = "2026-01-01" });
        var invoice = await InvoiceAsync(Line(service, "1"));

        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.BadRequest, CreditNote(invoice, (invoice.Lines.Single().Id, "1", "restock"))))
            .ShouldBe("sales.credit_note.disposition_invalid", "Un servicio no vuelve a un almacén.");
        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "1", "none"));

        note.Header.Total.ShouldBe(2000m);
        (await CodeAsync("POST", $"{Route}/returns/from-credit-note", HttpStatusCode.Conflict, new { creditNoteId = note.Header.Id }))
            .ShouldBe("sales.nothing_pending", "No hay mercancía que recibir.");
    }

    [Fact]
    public async Task A_debit_note_adjusts_the_price_of_an_invoice_line_or_adds_another_charge()
    {
        var product = await ProductAsync("DEBITO", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "3"));
        var line = invoice.Lines.Single().Id;

        (await CodeAsync("POST", $"{Route}/debit-notes/from-invoice", HttpStatusCode.BadRequest, new
        {
            invoiceId = invoice.Header.Id, reason = "Ajuste", lines = new[] { new { invoiceLineId = line, quantity = "4", unitPrice = "10" } },
        })).ShouldBe("sales.debit_note.line_invalid", "Un ajuste no supera lo facturado.");

        var debit = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/debit-notes/from-invoice", new
        {
            invoiceId = invoice.Header.Id, reason = "Ajuste de precio y flete", issue = true,
            lines = new object[]
            {
                new { invoiceLineId = line, quantity = "3", unitPrice = "100" },
                new { invoiceLineId = (Guid?)null, description = "Flete", quantity = "1", unitPrice = "5000" },
            },
        });

        (debit.Header.Status, debit.Header.Total, debit.Correction!.InvoiceId).ShouldBe(("issued", 5300m, invoice.Header.Id));
        debit.Lines.Select(l => (l.ProductId, l.Description, l.Total)).ShouldBe([(product.Id, invoice.Lines.Single().Description, 300m), (null, "Flete", 5000m)]);
        (await OnHandAsync(product, _stock.A)).ShouldBe(7m, "Un cargo no mueve existencias.");
        (await ReturnableAsync(invoice)).ShouldBe((3m, 0m, 3m), "Ni consume lo que se puede devolver.");
    }

    [Fact]
    public async Task A_draft_credit_note_is_deleted_instead_of_voided()
    {
        var product = await ProductAsync("BORRAR", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "2"));
        var draft = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", CreditNote(invoice, issue: false, (invoice.Lines.Single().Id, "2", "restock")));

        using var deleted = await AccessTestData.SendAsync(_client, "DELETE", $"{Route}/credit-notes/{draft.Header.Id}");
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await CodeAsync("GET", $"{Route}/credit-notes/{draft.Header.Id}", HttpStatusCode.NotFound, null)).ShouldBe("sales.document.not_found");
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM sales.return_line WHERE document_id = @Id", new { draft.Header.Id })).ShouldBe(0);
    }

    [Fact]
    public async Task An_issued_invoice_not_yet_transmitted_is_voided_with_a_reason_and_its_stock_comes_back_at_the_original_cost()
    {
        var product = await ProductAsync("ANULA", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "4"));
        (await _stock.MoveAsync(Receive(InventoryScenario.Line(product, _stock.A, 6) with { UnitCost = 3000 }))).IsSuccess.ShouldBeTrue();
        (await OnHandAsync(product, _stock.A)).ShouldBe(12m);

        (await CodeAsync("POST", $"{Route}/invoices/{invoice.Header.Id}/void", HttpStatusCode.BadRequest, new { reason = "" }))
            .ShouldBe("validation.failed", "Sin motivo no se anula.");
        var voided = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{invoice.Header.Id}/void", new { reason = "Error en el cliente" });

        (voided.Header.Status, voided.StatusReason, voided.Header.Number).ShouldBe(("voided", "Error en el cliente", invoice.Header.Number), "Conserva su número.");
        (await OnHandAsync(product, _stock.A)).ShouldBe(16m);
        (await _stock.ScalarAsync<decimal>(
            "SELECT unit_cost FROM inventory.stock_movement WHERE source_id = @Id AND qty_base > 0", new { invoice.Header.Id }))
            .ShouldBe(1000m, "Vuelve al costo con que salió.");
        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.BadRequest, CreditNote(invoice, (invoice.Lines.Single().Id, "1", "restock"))))
            .ShouldBe("sales.correction.invoice_invalid", "Una factura anulada ya no se corrige.");
    }

    [Fact]
    public async Task A_transmitted_invoice_is_not_voided_and_only_a_credit_note_is_allowed()
    {
        var product = await ProductAsync("TRANSMITIDA", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "2"));
        await _stock.ScalarAsync<int>(
            "UPDATE sales.document SET fiscal_status = 'transmitted' WHERE id = @Id RETURNING 1", new { invoice.Header.Id });

        var refused = await ProblemAsync("POST", $"{Route}/invoices/{invoice.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" });
        (refused.GetProperty("code").GetString(), refused.GetProperty("args").GetProperty("fiscalStatus").GetString())
            .ShouldBe(("sales.invoice.credit_note_required", "transmitted"));
        (await OnHandAsync(product, _stock.A)).ShouldBe(8m, "No se tocó nada.");

        var note = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", new { invoiceId = invoice.Header.Id, reason = "Anulación", disposition = "restock", issue = true });
        note.Header.Total.ShouldBe(invoice.Header.Total, "La nota crédito total sí se puede.");

        // La política genérica se configura por empresa mientras el paquete de país no registre la suya.
        await SetParameterAsync("sales.void.allowed_fiscal_states", "none,transmitted", branchId: null);
        var other = await InvoiceAsync(Line(product, "1"));
        await _stock.ScalarAsync<int>("UPDATE sales.document SET fiscal_status = 'transmitted' WHERE id = @Id RETURNING 1", new { other.Header.Id });
        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{other.Header.Id}/void", new { reason = "Error" })).Header.Status.ShouldBe("voided");
    }

    [Fact]
    public async Task An_invoice_with_applied_payments_is_not_voided_until_they_are_unapplied()
    {
        var product = await ProductAsync("PAGADA", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "1"));
        var receipt = Guid.NewGuid();
        _payments.Applied[invoice.Header.Id] = new AppliedPayments(500m, "COP", [receipt]);

        var refused = await ProblemAsync("POST", $"{Route}/invoices/{invoice.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" });
        refused.GetProperty("code").GetString().ShouldBe("sales.invoice.has_payments");
        (refused.GetProperty("args").GetProperty("applied").GetDecimal(), refused.GetProperty("args").GetProperty("payments").GetString())
            .ShouldBe((500m, receipt.ToString()), "Dice qué pagos desaplicar.");

        // Desaplicado, el pago queda como saldo a favor del cliente (en cartera) y la factura ya se anula.
        _payments.Applied.TryRemove(invoice.Header.Id, out _);
        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{invoice.Header.Id}/void", new { reason = "Error" })).Header.Status.ShouldBe("voided");
    }

    [Fact]
    public async Task An_invoice_with_issued_notes_is_voided_only_after_voiding_its_notes()
    {
        var product = await ProductAsync("CONNOTAS", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "3"));
        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "1", "none"));

        (await CodeAsync("POST", $"{Route}/invoices/{invoice.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" }))
            .ShouldBe("sales.invoice.has_corrections");
        var voidedNote = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/{note.Header.Id}/void", new { reason = "Nota errada" });
        voidedNote.Header.Status.ShouldBe("voided");
        (await ReturnableAsync(invoice)).ShouldBe((3m, 0m, 3m), "La nota anulada ya no cuenta como devuelto.");

        (await OkAsync<SalesDocumentResponse>("POST", $"{Route}/invoices/{invoice.Header.Id}/void", new { reason = "Error" })).Header.Status.ShouldBe("voided");
    }

    [Fact]
    public async Task A_credit_note_with_goods_received_and_a_return_are_not_voided()
    {
        var product = await ProductAsync("RECIBIDA", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "3"));
        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "3", "restock"));
        var received = await OkAsync<SalesDocumentResponse>("POST", $"{Route}/returns/from-credit-note", new
        {
            creditNoteId = note.Header.Id, issue = true, lines = new[] { new { creditNoteLineId = note.Lines.Single().Id, quantity = "1" } },
        });
        (await ReceivableAsync(note)).ShouldBe((3m, 1m, 2m), "Se recibe por partes.");

        (await CodeAsync("POST", $"{Route}/credit-notes/{note.Header.Id}/void", HttpStatusCode.Conflict, new { reason = "Error" }))
            .ShouldBe("sales.credit_note.has_returns");
        (await _stock.ScalarAsync<long>("SELECT count(*) FROM sales.document WHERE id = @Id AND voided_at IS NULL", new { received.Header.Id })).ShouldBe(1);
    }

    [Fact]
    public async Task Without_permission_corrections_cannot_be_read_or_written()
    {
        using var member = _api.ClientFor(await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId));
        using var anonymous = _api.CreateClient();
        var id = Guid.NewGuid();
        var reads = new List<string> { $"{Route}/invoices/{id}/returnable", $"{Route}/pos-tickets/{id}/returnable", $"{Route}/credit-notes/{id}/receivable" };
        var writes = new List<(string Method, string Route)>
        {
            ("POST", $"{Route}/credit-notes/from-invoice"), ("POST", $"{Route}/debit-notes/from-invoice"), ("POST", $"{Route}/returns/from-credit-note"),
            ("POST", $"{Route}/invoices/{id}/void"), ("POST", $"{Route}/pos-tickets/{id}/void"), ("POST", $"{Route}/credit-notes/{id}/void"), ("POST", $"{Route}/debit-notes/{id}/void"),
        };
        foreach (var kind in new[] { "credit-notes", "debit-notes", "returns" })
        {
            reads.AddRange([$"{Route}/{kind}", $"{Route}/{kind}/{id}"]);
            writes.AddRange([("POST", $"{Route}/{kind}/{id}/issue"), ("DELETE", $"{Route}/{kind}/{id}"), ("POST", $"{Route}/{kind}/{id}/approvals")]);
        }

        foreach (var route in reads)
        {
            await AccessTestData.ShouldFailAsync(await member.GetAsync(route, Ct), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await anonymous.GetAsync(route, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        foreach (var (method, route) in writes)
        {
            await AccessTestData.ShouldFailAsync(await AccessTestData.SendAsync(member, method, route, new { }), HttpStatusCode.Forbidden, "auth.permission_denied");
            (await AccessTestData.SendAsync(anonymous, method, route, new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_seller_can_read_invoices_but_not_create_credit_notes_nor_void()
    {
        var product = await ProductAsync("VENDEDOR", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "2"));
        var role = await AccessTestData.CreateRoleAsync(_client, "Solo factura", [SalesPermissions.InvoiceRead, SalesPermissions.InvoiceCreate]);
        var sellerUser = await IdentityTestData.CreateUserAsync(fixture.AppServices, _admin.TenantId);
        await AccessTestData.AssignAsync(_client, sellerUser.Id, role.Id, "branch", _stock.Structure.BranchA);
        using var seller = _api.ClientFor(sellerUser);

        (await CodeAsync("POST", $"{Route}/credit-notes/from-invoice", HttpStatusCode.Forbidden, CreditNote(invoice, (invoice.Lines.Single().Id, "1", "restock")), seller))
            .ShouldBe("auth.permission_denied");
        (await CodeAsync("POST", $"{Route}/invoices/{invoice.Header.Id}/void", HttpStatusCode.Forbidden, new { reason = "Error" }, seller))
            .ShouldBe("auth.permission_denied", "Anular es un permiso aparte.");
    }

    [Fact]
    public async Task Another_tenant_neither_sees_nor_corrects_these_documents()
    {
        var product = await ProductAsync("AJENA", price: "1000", stock: 10);
        var invoice = await InvoiceAsync(Line(product, "2"));
        var note = await CreditNoteAsync(invoice, (invoice.Lines.Single().Id, "1", "restock"));
        var ticket = await SaleAsync("pos-tickets", Line(product, "1"));
        using var intruder = _api.ClientFor(await IdentityTestData.CreateUserAsync(
            fixture.AppServices, await fixture.CreateTenantAsync(plan: "sme"), administrator: true));

        (await GetAsync<Erp.BuildingBlocks.Pagination.CursorPage<SalesDocumentSummary>>($"{Route}/credit-notes", intruder)).Items.ShouldBeEmpty();
        (await GetAsync<Erp.BuildingBlocks.Pagination.CursorPage<SalesDocumentSummary>>($"{Route}/pos-tickets", intruder)).Items.ShouldBeEmpty();
        foreach (var (method, route, body) in new (string, string, object?)[]
        {
            ("GET", $"{Route}/credit-notes/{note.Header.Id}", null),
            ("GET", $"{Route}/invoices/{invoice.Header.Id}/returnable", null),
            ("GET", $"{Route}/credit-notes/{note.Header.Id}/receivable", null),
            ("POST", $"{Route}/credit-notes/from-invoice", new { invoiceId = invoice.Header.Id, reason = "x", disposition = "restock" }),
            ("POST", $"{Route}/debit-notes/from-invoice", new { invoiceId = invoice.Header.Id, reason = "x", lines = new[] { new { description = "x", quantity = "1", unitPrice = "1" } } }),
            ("POST", $"{Route}/returns/from-credit-note", new { creditNoteId = note.Header.Id }),
            ("POST", $"{Route}/invoices/{invoice.Header.Id}/void", new { reason = "x" }),
            ("GET", $"{Route}/pos-tickets/{ticket.Header.Id}", null),
            ("GET", $"{Route}/pos-tickets/{ticket.Header.Id}/returnable", null),
            ("POST", $"{Route}/pos-tickets/{ticket.Header.Id}/void", new { reason = "x" }),
            ("POST", $"{Route}/credit-notes/from-invoice", new { invoiceId = ticket.Header.Id, reason = "x", disposition = "restock" }),
            ("POST", $"{Route}/credit-notes/{note.Header.Id}/void", new { reason = "x" }),
        })
        {
            (await CodeAsync(method, route, HttpStatusCode.NotFound, body, intruder)).ShouldBe("sales.document.not_found", route);
        }

        (await GetAsync<SalesDocumentResponse>($"{Route}/invoices/{invoice.Header.Id}")).Header.Status.ShouldBe("issued");
    }

    private Task<SalesDocumentResponse> InvoiceAsync(params object[] lines) => SaleAsync("invoices", lines);

    private async Task<SalesDocumentResponse> SaleAsync(string kind, params object[] lines) =>
        await OkAsync<SalesDocumentResponse>("POST", $"{Route}/{kind}", new
        {
            branchId = _stock.Structure.BranchA,
            partyId = _customer,
            warehouseId = _stock.A.WarehouseId,
            payment = new { kind = "cash" },
            lines,
            issue = true,
        });

    private static object Line(Product product, string quantity) => new { productId = product.Id, quantity, discountPercent = "0" };

    private static object CreditNote(SalesDocumentResponse invoice, params (Guid Line, string Quantity, string Disposition)[] lines) =>
        CreditNote(invoice, true, lines);

    private static object CreditNote(SalesDocumentResponse invoice, bool issue, params (Guid Line, string Quantity, string Disposition)[] lines) => new
    {
        invoiceId = invoice.Header.Id,
        reason = "Devolución",
        issue,
        lines = lines.Select(l => new { invoiceLineId = l.Line, quantity = l.Quantity, disposition = l.Disposition }).ToArray(),
    };

    private Task<SalesDocumentResponse> CreditNoteAsync(SalesDocumentResponse invoice, params (Guid Line, string Quantity, string Disposition)[] lines) =>
        OkAsync<SalesDocumentResponse>("POST", $"{Route}/credit-notes/from-invoice", CreditNote(invoice, lines));

    private async Task<(decimal Quantity, decimal Linked, decimal Pending)> ReturnableAsync(SalesDocumentResponse invoice)
    {
        var line = (await GetAsync<IReadOnlyList<LinkedLineResponse>>($"{Route}/invoices/{invoice.Header.Id}/returnable")).Single();
        return (line.Quantity, line.Linked, line.Pending);
    }

    private async Task<(decimal Quantity, decimal Linked, decimal Pending)> ReceivableAsync(SalesDocumentResponse note)
    {
        var line = (await GetAsync<IReadOnlyList<LinkedLineResponse>>($"{Route}/credit-notes/{note.Header.Id}/receivable")).Single();
        return (line.Quantity, line.Linked, line.Pending);
    }

    private async Task<Product> ProductAsync(string sku, string price, decimal stock)
    {
        var product = await _stock.CreateProductAsync(sku);
        await IdOfAsync("POST", "/api/v1/catalog/prices", new { priceListId = _priceList, productId = product.Id, unit = "unit", price, validFrom = "2026-01-01" });
        (await _stock.MoveAsync(Receive(InventoryScenario.Line(product, _stock.A, stock)))).IsSuccess.ShouldBeTrue();
        return product;
    }

    private Task<decimal> OnHandAsync(Product product, StockPlace place) => _stock.ScalarAsync<decimal>(
        "SELECT COALESCE(sum(on_hand), 0) FROM inventory.stock_balance WHERE product_id = @Id AND warehouse_id = @Warehouse",
        new { product.Id, Warehouse = place.WarehouseId });

    private Task<Guid?> RuleSetOfAsync(Guid documentId) =>
        _stock.ScalarAsync<Guid?>("SELECT tax_rule_set_id FROM sales.document WHERE id = @Id", new { Id = documentId });

    /// <summary>Publica una versión nueva de las reglas de impuestos con una tarifa general.</summary>
    /// <param name="rate">Tarifa del impuesto.</param>
    /// <param name="withheld">Retención con su tarifa y su base mínima.</param>
    private async Task<Guid> PublishTaxAsync(decimal rate, (decimal Rate, decimal Minimum)? withheld = null)
    {
        // Servicios propios con un publicador de prueba, como en DocumentScenario: el del fixture no tiene mensajería.
        var configuration = ErpServices.Configuration(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogAppConnectionString,
        });
        var collection = ErpServices.Application(configuration, fixture.DataProtection);
        collection.RemoveAll<IIntegrationEventPublisher>();
        collection.AddSingleton<IIntegrationEventPublisher>(new Documents.FailingPublisher());
        await using var provider = collection.BuildServiceProvider();
        return await provider.GetRequiredService<TenantScopeFactory>().ExecuteAsync(_stock.TenantId, async (services, ct) =>
        {
            var sets = services.GetRequiredService<IRuleSetRepository>();
            var draft = await sets.FindCurrentAsync(TaxRules.RuleSetCode, ct) is { } current
                ? current.NewDraft().Value
                : RuleSet.Create(TaxRules.RuleSetCode, "Impuestos de prueba", TaxRules.Definition).Value;
            // TODO-LEGAL: códigos, tarifas y bases inventados para la prueba.
            Save("general", null, "TAX_A", rate, withholding: false);
            if (withheld is { } held)
            {
                var reached = new ComparisonCondition(
                    TaxRules.WithholdingBaseAmount, RuleOperator.GreaterThanOrEqual, [new LiteralOperand(RuleValue.From(held.Minimum))]);
                Save("held", reached, "HELD", held.Rate, withholding: true);
            }

            void Save(string code, RuleCondition? condition, string tax, decimal percent, bool withholding)
            {
                var rule = new Rule(
                    code, 10, RuleCombination.Cumulative, new DateOnly(2026, 1, 1), null, condition,
                    new Dictionary<string, RuleValue>
                    {
                        [TaxRules.TaxCode] = RuleValue.From(tax), [TaxRules.TaxRate] = RuleValue.From(percent),
                        [TaxRules.Withholding] = RuleValue.From(withholding),
                    });
                draft.SaveRule(draft.Rules.SingleOrDefault(r => r.Code == code)?.Id, rule, null, TaxRules.Definition, ValueUnitTable.Create([]).Value)
                    .IsSuccess.ShouldBeTrue();
            }

            sets.Add(draft);
            await sets.SaveChangesAsync(ct);
            var published = await services.GetRequiredService<RuleSetPublisher>().PublishAsync(draft.Id, "Prueba", sets.GetRowVersion(draft), ct);
            published.IsSuccess.ShouldBeTrue(published.IsFailure ? published.Error.Code : null);
            return draft.Id;
        }, Ct);
    }

    private async Task SetParameterAsync(string key, string value, Guid? branchId)
    {
        using var response = await AccessTestData.SendAsync(
            _client, "PUT", $"{TenantSettingsEndpoints.ParametersRoute}/{key}", new { companyId = _stock.Structure.Company, branchId, value });
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private async Task<Guid> IdOfAsync(string method, string route, object body, string? idProperty = "id")
    {
        using var response = await AccessTestData.SendAsync(_client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(text);
        return idProperty is null ? Guid.Empty : JsonDocument.Parse(text).RootElement.GetProperty(idProperty).GetGuid();
    }

    private async Task<T> GetAsync<T>(string route, HttpClient? client = null)
    {
        using var response = await (client ?? _client).GetAsync(route, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<T> OkAsync<T>(string method, string route, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private async Task<JsonElement> ProblemAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null)
    {
        using var response = await AccessTestData.SendAsync(client ?? _client, method, route, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<string> CodeAsync(string method, string route, HttpStatusCode status, object? body, HttpClient? client = null) =>
        (await ProblemAsync(method, route, status, body, client)).GetProperty("code").GetString()!;

    /// <summary>Pagos aplicados por documento, como los informaría cartera.</summary>
    private sealed class FakeInvoicePayments : IInvoicePaymentsApi
    {
        public ConcurrentDictionary<Guid, AppliedPayments> Applied { get; } = new();

        public Task<AppliedPayments> GetAppliedAsync(Guid documentId, CancellationToken cancellationToken) =>
            Task.FromResult(Applied.GetValueOrDefault(documentId, AppliedPayments.None));
    }
}
