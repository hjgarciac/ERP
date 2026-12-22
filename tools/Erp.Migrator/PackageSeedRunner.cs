using Dapper;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Localization.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.Migrator;

/// <param name="Companies">Una entrada por empresa con paquete.</param>
/// <param name="Error">Motivo si el tenant entero falló.</param>
public sealed record PackageSeedResult(Guid TenantId, string TenantName, IReadOnlyList<CompanySeedReport> Companies, string? Error);

/// <summary>
/// Parte de <c>up</c>: aplica a cada empresa los datos versionados de su paquete de país. También a los tenants suspendidos, que
/// al reactivarse deben estar al día. Se puede repetir.
/// </summary>
public sealed class PackageSeedRunner(TenantScopeFactory scopes, IConfiguration configuration)
{
    public async Task<IReadOnlyList<PackageSeedResult>> RunAsync(CancellationToken cancellationToken)
    {
        IEnumerable<(Guid Id, string Name)> tenants;
        await using (var connection = new NpgsqlConnection(
            configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)))
        {
            tenants = await connection.QueryAsync<(Guid, string)>(new CommandDefinition(
                "SELECT id, name FROM platform.tenant WHERE status IN ('active', 'suspended') ORDER BY id",
                cancellationToken: cancellationToken));
        }

        List<PackageSeedResult> results = [];
        foreach (var (id, name) in tenants)
        {
            try
            {
                var companies = await scopes.ExecuteEvenIfSuspendedAsync(
                    id, (services, ct) => services.GetRequiredService<IPackageSeeder>().SeedAsync(ct), cancellationToken);
                results.Add(new(id, name, companies, null));
            }
#pragma warning disable CA1031 // Un tenant con problemas no impide actualizar los demás; queda en el resultado.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                results.Add(new(id, name, [], ex.Message));
            }
        }

        return results;
    }

    /// <summary>Escribe solo lo que cambió o necesita atención.</summary>
    /// <returns>Si no falló ninguna empresa.</returns>
    public static bool Write(IReadOnlyList<PackageSeedResult> results, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(output);
        var companies = results.Sum(r => r.Companies.Count);
        output.WriteLine($"Paquetes de localización: {companies} empresas revisadas.");
        foreach (var result in results)
        {
            if (result.Error is not null)
            {
                output.WriteLine($"{result.TenantId}  {result.TenantName,-30}  ERROR: {result.Error}");
            }

            foreach (var company in result.Companies.Where(c => c.Status != PackageSeedStatus.Unchanged || c.Kept.Count > 0))
            {
                var text = company.Status switch
                {
                    PackageSeedStatus.Failed => $"ERROR: {company.Error?.Code} {company.Error?.Message}",
                    PackageSeedStatus.RulesPending => "REGLAS PENDIENTES: el tenant tiene un borrador abierto; que lo publique o descarte y repita up",
                    PackageSeedStatus.Applied => "datos aplicados",
                    _ => "sin cambios",
                };
                var kept = company.Kept.Count > 0 ? $" (cambiadas por el tenant, no se tocaron: {string.Join(", ", company.Kept)})" : string.Empty;
                output.WriteLine($"{result.TenantId}  {company.CompanyId}  {company.Package} {company.Version}  {text}{kept}");
            }
        }

        return results.All(r => r.Error is null && r.Companies.All(c => c.Status != PackageSeedStatus.Failed));
    }
}
