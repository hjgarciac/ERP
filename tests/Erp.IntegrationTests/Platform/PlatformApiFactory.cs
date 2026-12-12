using System.Collections.Concurrent;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform.Application.Tenants;
using Erp.Modules.Platform.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Platform;

/// <summary>
/// Erp.Api con el endpoint de tenants de prueba habilitado, el catálogo real del contenedor de PostgreSQL y un
/// proveedor de identidad simulado en lugar de la Admin API de Keycloak.
/// </summary>
public sealed class PlatformApiFactory(PostgresFixture fixture) : ApiFactory
{
    internal FakeIdentityProvisioning Identity { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Platform", fixture.CatalogAppConnectionString);
        builder.UseSetting("Platform:TestTenants:Enabled", "true");
        builder.UseSetting("Platform:TestTenants:DefaultShardKey", PostgresFixture.Shard1);
    }

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        // Las cadenas de conexión de los shards se cifraron con las claves del fixture.
        services.RemoveAll<IDataProtectionProvider>();
        services.AddSingleton(fixture.DataProtection);
        // El alta abre un alcance del tenant recién creado para registrar a su administrador: hace falta el catálogo real.
        services.RemoveAll<ITenantShardResolver>();
        services.AddScoped<ITenantShardResolver>(sp => sp.GetRequiredService<CatalogTenantShardResolver>());
        services.RemoveAll<IIdentityProvisioning>();
        services.AddSingleton<IIdentityProvisioning>(Identity);
    }
}

internal sealed class FakeIdentityProvisioning : IIdentityProvisioning
{
    private readonly ConcurrentDictionary<string, Result<Guid>> _outcomes = new(StringComparer.Ordinal);

    public ConcurrentQueue<(Guid TenantId, TenantAdminUser Admin, string Password)> Created { get; } = new();

    public ConcurrentQueue<Guid> Deleted { get; } = new();

    /// <summary>Resultado forzado para un nombre de usuario; por defecto se crea con un id nuevo.</summary>
    public void Fail(string username, Error error) => _outcomes[username] = Result.Failure<Guid>(error);

    public Task<Result<Guid>> CreateTenantAdminAsync(
        Guid tenantId, TenantAdminUser admin, string temporaryPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(admin);
        if (_outcomes.TryGetValue(admin.Username, out var forced))
        {
            return Task.FromResult(forced);
        }

        Created.Enqueue((tenantId, admin, temporaryPassword));
        return Task.FromResult(Result.Success(Guid.CreateVersion7()));
    }

    public Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        Deleted.Enqueue(userId);
        return Task.CompletedTask;
    }
}
