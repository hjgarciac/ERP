using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.XX.Documents;

/// <summary>Mientras el organismo no lo haya aceptado, el documento se anula; después solo se acredita.</summary>
// TODO-LEGAL: estados y plazos en los que la norma permite anular.
internal sealed class TemplateAnnulmentPolicy : IAnnulmentPolicy
{
    public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.FiscalStatus is TemplateDocumentStates.Accepted or TemplateDocumentStates.Contingency
            ? AnnulmentDecision.CreditNote
            : AnnulmentDecision.Void);
    }
}
