using Erp.Localization.Abstractions.Companies;

namespace Erp.Localization.Abstractions.Documents;

/// <summary>Cómo se corrige un documento emitido.</summary>
public enum AnnulmentDecision
{
    /// <summary>Se anula, con motivo: aún no ha pasado por el organismo fiscal.</summary>
    Void = 1,

    /// <summary>No se anula: se emite una nota crédito que lo reverse.</summary>
    CreditNote = 2,
}

/// <summary>Documento emitido que se quiere anular.</summary>
/// <param name="FiscalStatus">Estado fiscal actual.</param>
/// <param name="DocumentDate">Fecha del documento, en la zona de la sucursal.</param>
public sealed record AnnulmentRequest(
    ActivePackage? Package,
    Guid CompanyId,
    Guid DocumentId,
    string DocumentType,
    string FiscalStatus,
    DateOnly? DocumentDate,
    DateTimeOffset? IssuedAt);

/// <summary>
/// Decide si un documento emitido se puede anular o solo admite nota crédito: qué estados fiscales cuentan como
/// «transmitido» cambia de un país a otro. Se consulta ANTES de la transacción y no hace llamados externos.
/// </summary>
public interface IAnnulmentPolicy
{
    Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken);
}

/// <summary>Sin paquete que diga otra cosa, se anula solo lo que nunca salió de la empresa.</summary>
internal sealed class UntransmittedAnnulmentPolicy : IAnnulmentPolicy
{
    public Task<AnnulmentDecision> DecideAsync(AnnulmentRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.FiscalStatus == FiscalStateModel.Initial ? AnnulmentDecision.Void : AnnulmentDecision.CreditNote);
}
