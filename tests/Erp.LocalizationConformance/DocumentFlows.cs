using System.Text.Json;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Purchasing.Infrastructure;
using Erp.Modules.Sales.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.LocalizationConformance;

/// <summary>Documento emitido por la Api y cómo se corrige.</summary>
/// <param name="Correct">Lo anula o lo acredita, según lo que admita su tipo, y comprueba el resultado.</param>
internal sealed record IssuedDocument(Guid Id, string Type, JsonElement Body, Func<Task> Correct)
{
    public Guid Line => Body.GetProperty("lines")[0].GetProperty("id").GetGuid();
}

/// <summary>
/// Cómo se llega a un documento emitido de cada tipo del núcleo. Un tipo nuevo necesita aquí su flujo: sin él la suite falla,
/// para que ningún documento quede sin probar en los países instalados.
/// </summary>
internal sealed class DocumentFlows
{
    private const string Sales = "/api/v1/sales";
    private const string Purchasing = "/api/v1/purchasing";

    private readonly ConformanceCompany _company;
    private readonly Dictionary<string, Func<Task<IssuedDocument>>> _flows;

    public DocumentFlows(ConformanceCompany company)
    {
        _company = company;
        _flows = new(StringComparer.Ordinal)
        {
            ["sales.quote"] = () => IssueAsync("sales.quote", $"{Sales}/quotes", Sale(), Void),
            ["sales.order"] = () => IssueAsync("sales.order", $"{Sales}/orders", Sale(), d => StateAsync($"{Sales}/orders/{d.Id}/cancel", "cancelled")),
            ["sales.invoice"] = () => IssueAsync("sales.invoice", $"{Sales}/invoices", Sale(), d => StateAsync($"{Sales}/invoices/{d.Id}/void", "voided")),
            ["sales.pos_ticket"] = () => IssueAsync("sales.pos_ticket", $"{Sales}/pos-tickets", Sale(), d => StateAsync($"{Sales}/pos-tickets/{d.Id}/void", "voided")),
            ["sales.credit_note"] = CreditNoteAsync,
            ["sales.debit_note"] = DebitNoteAsync,
            ["sales.return"] = async () => await IssueAsync(
                "sales.return", $"{Sales}/returns/from-credit-note", new { creditNoteId = (await CreditNoteAsync()).Id, issue = true }, NotVoidable),
            ["purchasing.requisition"] = () => IssueAsync("purchasing.requisition", $"{Purchasing}/requisitions", Purchase(null), Void),
            ["purchasing.order"] = () => IssueAsync(
                "purchasing.order", $"{Purchasing}/orders", Purchase(_company.Party), d => StateAsync($"{Purchasing}/orders/{d.Id}/cancel", "cancelled")),
            ["purchasing.receipt"] = ReceiptAsync,
            ["purchasing.invoice"] = PurchaseInvoiceAsync,
            ["purchasing.support_document"] = SupportDocumentAsync,
            ["purchasing.return"] = async () => await ReturnToSupplierAsync(await ReceiptAsync()),
            ["purchasing.credit_note"] = async () => await SupplierCreditAsync(await PurchaseInvoiceAsync()),
        };
    }

    public static IReadOnlyList<string> Types { get; } =
    [
        "sales.quote", "sales.order", "sales.invoice", "sales.pos_ticket", "sales.credit_note", "sales.debit_note", "sales.return",
        "purchasing.requisition", "purchasing.order", "purchasing.receipt", "purchasing.invoice", "purchasing.support_document",
        "purchasing.return", "purchasing.credit_note",
    ];

    /// <summary>
    /// Solo existen donde el paquete lo pide, y sobre documentos con retenciones: los prueba <see cref="VenezuelanCertificateTests"/>.
    /// </summary>
    public static IReadOnlyList<string> TypesOfSomePackages { get; } = ["purchasing.withholding_certificate"];

    public Task<IssuedDocument> IssueAsync(string type) => _flows[type]();

    public async Task<IssuedDocument> CreditAsync(IssuedDocument invoice) => await IssueAsync(
        "sales.credit_note",
        $"{Sales}/credit-notes/from-invoice",
        new { invoiceId = invoice.Id, reason = "Conformidad", disposition = "restock", issue = true },
        d => StateAsync($"{Sales}/credit-notes/{d.Id}/void", "voided"));

    /// <summary>Trabaja con el documento y el motor de su módulo.</summary>
    public static Task<T> WithDocumentAsync<T>(
        ConformanceCompany company, string type, Guid id, Func<IServiceProvider, IDocumentWork, Document, CancellationToken, Task<T>> work) =>
        company.InScopeAsync(async (services, ct) =>
        {
            IDocumentWork engine = type.StartsWith("sales.", StringComparison.Ordinal)
                ? new DocumentWork<SalesDbContext>(services.GetRequiredService<DocumentEngine<SalesDbContext>>())
                : new DocumentWork<PurchasingDbContext>(services.GetRequiredService<DocumentEngine<PurchasingDbContext>>());
            var document = await engine.FindAsync(id, ct);
            document.ShouldNotBeNull();
            return await work(services, engine, document, ct);
        });

    private async Task<IssuedDocument> CreditNoteAsync() => await CreditAsync(await IssueAsync("sales.invoice"));

    private async Task<IssuedDocument> DebitNoteAsync()
    {
        var invoice = await IssueAsync("sales.invoice");
        return await IssueAsync(
            "sales.debit_note",
            $"{Sales}/debit-notes/from-invoice",
            new { invoiceId = invoice.Id, reason = "Conformidad", lines = new[] { new { invoiceLineId = invoice.Line, quantity = "1", unitPrice = "3" } }, issue = true },
            d => StateAsync($"{Sales}/debit-notes/{d.Id}/void", "voided"));
    }

    private async Task<IssuedDocument> ReceiptAsync()
    {
        var order = await IssueAsync("purchasing.order");
        return await IssueAsync(
            "purchasing.receipt", $"{Purchasing}/receipts/from-order", new { orderId = order.Id, issue = true }, d => ReturnToSupplierAsync(d));
    }

    private async Task<IssuedDocument> PurchaseInvoiceAsync()
    {
        var receipt = await ReceiptAsync();
        return await IssueAsync(
            "purchasing.invoice",
            $"{Purchasing}/invoices/from-receipts",
            new { receiptIds = new[] { receipt.Id }, supplierNumber = NewNumber(), issue = true },
            d => SupplierCreditAsync(d));
    }

    private async Task<IssuedDocument> SupportDocumentAsync()
    {
        var receipt = await ReceiptAsync();
        return await IssueAsync(
            "purchasing.support_document",
            $"{Purchasing}/support-documents/from-receipts",
            new { receiptIds = new[] { receipt.Id }, issue = true },
            d => SupplierCreditAsync(d));
    }

    private Task<IssuedDocument> ReturnToSupplierAsync(IssuedDocument receipt) => IssueAsync(
        "purchasing.return",
        $"{Purchasing}/returns/from-receipt",
        new { receiptId = receipt.Id, reason = "Conformidad", lines = new[] { new { receiptLineId = receipt.Line, quantity = "1" } }, issue = true },
        Void);

    private Task<IssuedDocument> SupplierCreditAsync(IssuedDocument invoice) => IssueAsync(
        "purchasing.credit_note",
        $"{Purchasing}/credit-notes/from-invoice",
        new
        {
            invoiceId = invoice.Id, supplierNumber = NewNumber(), reason = "Conformidad",
            lines = new[] { new { invoiceLineId = invoice.Line, quantity = "1", unitPrice = "2" } }, issue = true,
        },
        Void);

    private async Task<IssuedDocument> IssueAsync(string type, string route, object body, Func<IssuedDocument, Task> correct)
    {
        var response = await _company.SendAsync("POST", route, body);
        response.GetProperty("header").GetProperty("status").GetString().ShouldBe("issued", type);
        IssuedDocument? issued = null;
        issued = new IssuedDocument(response.GetProperty("header").GetProperty("id").GetGuid(), type, response, () => correct(issued!));
        return issued;
    }

    private async Task StateAsync(string route, string status) =>
        (await _company.SendAsync("POST", route, new { reason = "Conformidad" })).GetProperty("header").GetProperty("status").GetString().ShouldBe(status);

    /// <summary>Tipos sin anulación en la Api: la admite su ciclo de vida.</summary>
    private Task Void(IssuedDocument document) => VoidWithEngineAsync(document, expectedError: null);

    private Task NotVoidable(IssuedDocument document) => VoidWithEngineAsync(document, "sales.return.not_voidable");

    private async Task VoidWithEngineAsync(IssuedDocument document, string? expectedError)
    {
        var result = await WithDocumentAsync(_company, document.Type, document.Id, (_, engine, d, ct) =>
            engine.TransitionAsync(d.Id, DocumentTrack.Lifecycle, DocumentStates.Void, "Conformidad", ct));
        (result.IsFailure ? result.Error.Code : null).ShouldBe(expectedError);
        if (result.IsSuccess)
        {
            result.Value.IsVoided.ShouldBeTrue();
        }
    }

    /// <summary>El número del proveedor no se repite en la empresa.</summary>
    private static string NewNumber() => Guid.CreateVersion7().ToString("N")[^12..];

    private object Sale() => new
    {
        branchId = _company.Branch,
        partyId = _company.Party,
        warehouseId = _company.Stock.A.WarehouseId,
        payment = new { kind = "credit", creditDays = 30 },
        lines = new[] { new { productId = _company.Product.Id, quantity = "3" } },
        issue = true,
    };

    private object Purchase(Guid? supplier) => new
    {
        branchId = _company.Branch,
        supplierId = supplier,
        warehouseId = _company.Stock.A.WarehouseId,
        lines = new[] { new { productId = _company.Product.Id, quantity = "4", unitPrice = "12.35" } },
        issue = true,
    };
}

/// <summary>Lo que la suite usa del motor de documentos, sin importar el módulo.</summary>
internal interface IDocumentWork
{
    Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken);

    Task<Erp.SharedKernel.Results.Result<Erp.Documents.Calculation.DocumentCalculationResult>> CalculateAsync(
        Document document, CancellationToken cancellationToken);

    Task<Erp.SharedKernel.Results.Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, CancellationToken cancellationToken);
}

internal sealed class DocumentWork<TContext>(DocumentEngine<TContext> engine) : IDocumentWork
    where TContext : Erp.BuildingBlocks.Persistence.ModuleDbContext
{
    public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) => engine.FindAsync(id, cancellationToken);

    public Task<Erp.SharedKernel.Results.Result<Erp.Documents.Calculation.DocumentCalculationResult>> CalculateAsync(
        Document document, CancellationToken cancellationToken) => engine.CalculateAsync(document, cancellationToken);

    public Task<Erp.SharedKernel.Results.Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, CancellationToken cancellationToken) =>
        engine.TransitionAsync(id, track, transition, reason, null, cancellationToken);
}
