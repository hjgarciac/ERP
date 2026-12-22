using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.XX.Documents;

/// <summary>Estados fiscales de los documentos que se transmiten. Los que no se transmiten no tienen ninguno.</summary>
// TODO-LEGAL: qué documentos se transmiten y con qué estados.
internal sealed class TemplateDocumentStates : IDocumentStatePolicy
{
    public const string Pending = "pending";
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";
    public const string Contingency = "contingency";

    public const string Queue = "queue";
    public const string Accept = "accept";
    public const string Reject = "reject";
    public const string EnterContingency = "enter_contingency";

    public static readonly string[] Transmitted = ["sales.invoice", "sales.credit_note", "sales.debit_note"];

    private static readonly FiscalStateModel Model = new(
        [Pending, Accepted, Rejected, Contingency],
        [
            new FiscalTransition(Queue, [FiscalStateModel.Initial, Rejected], Pending),
            new FiscalTransition(Accept, [Pending, Contingency], Accepted),
            new FiscalTransition(Reject, [Pending, Contingency], Rejected, RequiresReason: true),
            new FiscalTransition(EnterContingency, [Pending], Contingency),
        ],
        OnIssue: Queue);

    public FiscalStateModel? For(string documentType) => Transmitted.Contains(documentType, StringComparer.Ordinal) ? Model : null;
}
