using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.VE.Documents;

/// <summary>
/// Estados de la factura y las notas digitales. Emitir aquí numera el documento; solo vale como factura cuando la imprenta digital autorizada le
/// asigna su número de control (ADR-0042).
/// </summary>
// TODO-LEGAL: la guía de despacho y los comprobantes de retención también pueden ir por la imprenta digital; aún no se transmiten.
internal sealed class VenezuelanDocumentStates : IDocumentStatePolicy
{
    /// <summary>Numerado y contabilizado aquí; aún sin número de control.</summary>
    public const string Issued = "issued";

    /// <summary>Con número de control.</summary>
    public const string Assigned = "assigned";
    public const string Rejected = "rejected";

    /// <summary>Con número de control y enviado al cliente.</summary>
    public const string Delivered = "delivered";

    /// <summary>La imprenta digital no contesta: se envía cuando vuelva.</summary>
    public const string Contingency = "contingency";

    public const string Emit = "emit";
    public const string Assign = "assign";
    public const string Reject = "reject";
    public const string Deliver = "deliver";
    public const string EnterContingency = "enter_contingency";

    public static readonly string[] Digital = ["sales.invoice", "sales.credit_note", "sales.debit_note"];

    private static readonly FiscalStateModel Model = new(
        [Issued, Assigned, Rejected, Delivered, Contingency],
        [
            new FiscalTransition(Emit, [FiscalStateModel.Initial, Rejected], Issued),
            new FiscalTransition(Assign, [Issued, Contingency], Assigned),
            new FiscalTransition(Reject, [Issued, Contingency], Rejected, RequiresReason: true),
            new FiscalTransition(Deliver, [Assigned], Delivered),
            new FiscalTransition(EnterContingency, [Issued], Contingency),
        ],
        OnIssue: Emit);

    public FiscalStateModel? For(string documentType) => Digital.Contains(documentType, StringComparer.Ordinal) ? Model : null;
}
