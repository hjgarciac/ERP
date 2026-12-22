using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Contracts;

public enum PackageSeedStatus
{
    /// <summary>Ya estaba al día.</summary>
    Unchanged = 1,

    /// <summary>Se aplicaron cambios.</summary>
    Applied = 2,

    /// <summary>Las reglas esperan a que el tenant publique o descarte su borrador del mismo conjunto.</summary>
    RulesPending = 3,

    /// <summary>No se aplicó nada.</summary>
    Failed = 4,
}

/// <summary>Resultado de aplicar un paquete a una empresa.</summary>
/// <param name="Version">Versión activa en la empresa.</param>
/// <param name="Kept">Reglas y unidades de valor que el tenant cambió y por eso no se actualizaron.</param>
/// <param name="Error">Motivo si falló.</param>
public sealed record CompanySeedReport(
    Guid CompanyId, string Package, string Version, PackageSeedStatus Status, IReadOnlyList<string> Kept, Error? Error);

/// <summary>
/// Aplica a las empresas del tenant actual los datos de su paquete de país. Repetirlo no cambia nada. Es para el migrador y el
/// worker: no comprueba permisos.
/// </summary>
public interface IPackageSeeder
{
    /// <returns>Una entrada por empresa con paquete.</returns>
    Task<IReadOnlyList<CompanySeedReport>> SeedAsync(CancellationToken cancellationToken);
}
