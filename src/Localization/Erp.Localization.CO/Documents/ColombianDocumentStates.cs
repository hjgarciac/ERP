using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.CO.Documents;

/// <summary>
/// Estados ante la DIAN de los documentos electrónicos. Emitido no es validado: el documento solo cuenta como expedido cuando la
/// DIAN lo valida y el cliente lo recibe.
/// </summary>
// TODO-LEGAL: qué documentos se transmiten, si todos se entregan y la contingencia.
internal sealed class ColombianDocumentStates : IDocumentStatePolicy
{
    /// <summary>Numerado y contabilizado aquí; la DIAN aún no responde.</summary>
    public const string Issued = "issued";
    public const string Validated = "validated";
    public const string Rejected = "rejected";

    /// <summary>Validado y recibido por el cliente.</summary>
    public const string Delivered = "delivered";

    /// <summary>Emitido aquí con el proveedor o la DIAN caídos: se transmite cuando vuelvan.</summary>
    public const string Contingency = "contingency";

    public const string Emit = "emit";
    public const string Validate = "validate";
    public const string Reject = "reject";
    public const string Deliver = "deliver";
    public const string EnterContingency = "enter_contingency";

    public static readonly string[] Electronic =
        ["sales.invoice", "sales.credit_note", "sales.debit_note", "sales.pos_ticket", "purchasing.support_document"];

    private static readonly FiscalStateModel Model = new(
        [Issued, Validated, Rejected, Delivered, Contingency],
        [
            new FiscalTransition(Emit, [FiscalStateModel.Initial, Rejected], Issued),
            new FiscalTransition(Validate, [Issued, Contingency], Validated),
            new FiscalTransition(Reject, [Issued, Contingency], Rejected, RequiresReason: true),
            new FiscalTransition(Deliver, [Validated], Delivered),
            new FiscalTransition(EnterContingency, [Issued], Contingency),
        ],
        OnIssue: Emit);

    public FiscalStateModel? For(string documentType) => Electronic.Contains(documentType, StringComparer.Ordinal) ? Model : null;
}
