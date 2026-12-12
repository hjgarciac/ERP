using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Identity;
using Erp.IntegrationTests.Support;
using Erp.Modules.Platform.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.IntegrationTests.Platform;

/// <summary>
/// Erp.Api con el endpoint de tenants de prueba habilitado, el catálogo real del contenedor de PostgreSQL y la
/// publicación de eventos anotada en memoria (el outbox se prueba en Messaging/).
/// </summary>
public sealed class PlatformApiFactory(PostgresFixture fixture) : ApiFactory
{
    public RecordingPublisher Published { get; } = new();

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
        // El alta abre un alcance del tenant recién creado para invitar a su administrador: hace falta el catálogo real.
        services.RemoveAll<ITenantShardResolver>();
        services.AddScoped<ITenantShardResolver>(sp => sp.GetRequiredService<CatalogTenantShardResolver>());
        services.RemoveAll<IIntegrationEventPublisher>();
        services.AddSingleton<IIntegrationEventPublisher>(Published);
    }
}
