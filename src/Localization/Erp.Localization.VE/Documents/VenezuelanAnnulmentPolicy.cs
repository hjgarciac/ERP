using Erp.Localization.Abstractions.Documents;

namespace Erp.Localization.VE.Documents;

/// <summary>
/// Sin número de control todavía no es una factura: se puede anular, también en contingencia. Con él, solo se corrige con una nota. Si no se sabe
/// si la imprenta ya lo recibió, el núcleo no deja anular hasta tener la respuesta.
/// </summary>
// TODO-LEGAL: confirmar cuándo se puede anular, qué hacer con el número que queda sin usar y cómo se informa.
internal sealed class VenezuelanAnnulmentPolicy : IAnnulmentPolicy
{
    public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult(request.FiscalStatus is VenezuelanDocumentStates.Assigned or VenezuelanDocumentStates.Delivered
            ? AnnulmentDecision.CreditNote
            : AnnulmentDecision.Void);
    }
}
