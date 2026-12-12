using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Migrator;

/// <param name="Outcome"><c>null</c> si falló: el motivo está en <paramref name="Error"/>.</param>
public sealed record AdministratorLinkResult(Guid TenantId, string TenantName, AdministratorLinkOutcome? Outcome, string? Error);

/// <summary>
/// Orden <c>link-administrators</c>: los tenants creados antes de que existieran las fichas de usuario tienen a su
/// administrador solo en Keycloak, y la Api lo rechaza. Registra esa ficha. Se puede repetir.
/// </summary>
public sealed class AdministratorLinker(TenantScopeFactory scopes, IConfiguration configuration)
{
    public async Task<IReadOnlyList<AdministratorLinkResult>> RunAsync(CancellationToken cancellationToken)
    {
        IEnumerable<(Guid Id, string Name)> tenants;
        await using (var connection = new NpgsqlConnection(
            configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)))
        {
            tenants = await connection.QueryAsync<(Guid, string)>(new CommandDefinition(
                "SELECT id, name FROM platform.tenant WHERE status IN ('active', 'suspended') ORDER BY id",
                cancellationToken: cancellationToken));
        }

        List<AdministratorLinkResult> results = [];
        foreach (var (id, name) in tenants)
        {
            try
            {
                var outcome = await scopes.ExecuteEvenIfSuspendedAsync(
                    id,
                    (services, ct) => services.GetRequiredService<IIdentityUsersApi>().LinkExistingAdministratorAsync(ct),
                    cancellationToken);
                results.Add(new(id, name, outcome, null));
            }
#pragma warning disable CA1031 // Un tenant con problemas no impide arreglar los demás; queda en el resultado.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                results.Add(new(id, name, null, ex.Message));
            }
        }

        return results;
    }

    /// <returns>Si todos los tenants quedaron con alguien que pueda entrar.</returns>
    public static bool Write(IReadOnlyList<AdministratorLinkResult> results, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(output);
        foreach (var result in results)
        {
            var text = result.Outcome switch
            {
                AdministratorLinkOutcome.AlreadyHasUsers => "ya tiene usuarios",
                AdministratorLinkOutcome.Linked => "administrador registrado",
                AdministratorLinkOutcome.NoAccount => "SIN CUENTA: no hay ninguna habilitada en Keycloak con este tenant_id",
                AdministratorLinkOutcome.Ambiguous => "VARIAS CUENTAS: deje habilitada solo la del administrador y repita la orden",
                _ => $"ERROR: {result.Error}",
            };
            output.WriteLine($"{result.TenantId}  {result.TenantName,-30}  {text}");
        }

        return results.All(r => r.Outcome is AdministratorLinkOutcome.AlreadyHasUsers or AdministratorLinkOutcome.Linked);
    }
}
