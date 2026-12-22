using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.CO.Documents;

/// <summary>Mientras la DIAN no lo haya validado, el documento se anula; después solo se corrige con una nota crédito.</summary>
// TODO-LEGAL: confirmar cuándo se puede anular y qué hacer con el número de un documento rechazado.
internal sealed class ColombianAnnulmentPolicy : IAnnulmentPolicy
{
    public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.FiscalStatus is ColombianDocumentStates.Validated or ColombianDocumentStates.Delivered
            ? AnnulmentDecision.CreditNote
            : AnnulmentDecision.Void);
    }
}
