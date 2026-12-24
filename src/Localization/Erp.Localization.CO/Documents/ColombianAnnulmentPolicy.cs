using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.CO.Documents;

/// <summary>
/// Mientras la DIAN no lo haya validado, el documento se anula; después solo se corrige con una nota crédito. En contingencia
/// tampoco se anula: el cliente ya pudo recibirlo.
/// </summary>
// TODO-LEGAL: confirmar cuándo se puede anular, también en contingencia, y qué hacer con el número de un documento rechazado.
internal sealed class ColombianAnnulmentPolicy : IAnnulmentPolicy
{
    public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.FiscalStatus is
            ColombianDocumentStates.Validated or ColombianDocumentStates.Delivered or ColombianDocumentStates.Contingency
            ? AnnulmentDecision.CreditNote
            : AnnulmentDecision.Void);
    }
}
