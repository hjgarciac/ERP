using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Organization.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>
/// Handler del worker: aplica el paquete en cuanto una empresa lo activa, sin esperar al siguiente despliegue. Repetirlo no
/// cambia nada. Si falla, Wolverine lo reintenta y termina en la cola de errores.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class CompanyLocalizationHandler
{
    public static Task Handle(
        CompanyLocalizationChanged message, ITenantContext tenant, TenantScopeFactory scopes, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant."),
            async (services, ct) =>
            {
                var reports = await services.GetRequiredService<IPackageSeeder>().SeedAsync(ct);
                if (reports.FirstOrDefault(r => r.CompanyId == message.CompanyId) is { Error: { } error } failed)
                {
                    throw new InvalidOperationException($"Paquete {failed.Package} {failed.Version}: {error.Code} {error.Message}");
                }
            },
            cancellationToken);
}
#pragma warning restore CA1062
