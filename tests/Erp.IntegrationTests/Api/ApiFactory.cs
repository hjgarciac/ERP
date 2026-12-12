using System.Security.Cryptography;
using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Wolverine;

namespace Erp.IntegrationTests.Api;

/// <summary>
/// Erp.Api en proceso. Los tokens se firman con una clave RSA local que la Api acepta en lugar de la de Keycloak:
/// el resto de la validación (emisor, audiencia, vigencia, algoritmo, política) es la de producción.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "https://keycloak.test/realms/erp";
    public const string Audience = "erp-api";

    private static readonly RSA Rsa = RSA.Create(2048);

    /// <summary>Tenants conocidos por la Api de prueba: por defecto todos activos.</summary>
    public InMemoryTenantCatalog Tenants { get; } = new();

    /// <summary>Eventos de seguridad registrados por la Api (en memoria: estas pruebas no tienen base).</summary>
    public InMemorySecurityLog SecurityLog { get; } = new();

    /// <summary>Usuarios del tenant: por defecto todo token es de alguien registrado y sin bloquear.</summary>
    public InMemoryTenantUsers Users { get; } = new();

    public InMemoryFeatureFlags Flags { get; } = new();

    public static RsaSecurityKey SigningKey { get; } = new(Rsa) { KeyId = "test-signing-key" };

    /// <summary>Access token como los de Keycloak para el usuario y tenant dados.</summary>
    public static string CreateToken(
        Guid? userId,
        Guid? tenantId,
        string? issuer = Issuer,
        string? audience = Audience,
        SecurityKey? signingKey = null,
        bool withSignature = true,
        TimeSpan? expiresIn = null,
        TimeSpan? lifetime = null,
        IDictionary<string, object>? extraClaims = null)
    {
        var now = DateTime.UtcNow;
        // Emitido hace un momento (o, si ya venció, en el pasado), con la vigencia total indicada.
        var validFor = lifetime ?? TimeSpan.FromMinutes(10);
        var expires = now + (expiresIn ?? (lifetime ?? TimeSpan.FromMinutes(5)));
        var issuedAt = expires - validFor;
        var claims = new Dictionary<string, object>(extraClaims ?? new Dictionary<string, object>());
        if (userId is { } sub)
        {
            claims["sub"] = sub.ToString();
        }

        if (tenantId is { } tenant)
        {
            claims["tenant_id"] = tenant.ToString();
        }

        claims["preferred_username"] = "usuario.prueba";
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = issuedAt,
            NotBefore = issuedAt,
            Expires = expires,
            Claims = claims,
            SigningCredentials = withSignature ? new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256) : null,
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseEnvironment("Testing");

        // Infraestructura no usada por estas pruebas: los checks solo se ejecutan en /health/ready.
        builder.UseSetting("ConnectionStrings:Platform", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
        builder.UseSetting("ConnectionStrings:Erp", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused");
        builder.UseSetting("ConnectionStrings:Redis", "127.0.0.1:1,abortConnect=false");
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@127.0.0.1:1/");
        builder.UseSetting("Authentication:Authority", Issuer);
        builder.UseSetting("Authentication:Audience", Audience);

        builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                // Metadata OIDC estática: sin llamadas de red a Keycloak.
                var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                configuration.SigningKeys.Add(SigningKey);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
            // Catálogo de tenants en memoria (sin base de plataforma) y claves de Data Protection solo en memoria.
            services.RemoveAll<ITenantShardResolver>();
            services.AddSingleton<ITenantShardResolver>(Tenants);
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.RemoveAll<ITenantUserResolver>();
            services.AddSingleton<ITenantUserResolver>(Users);
            // Sin base no hay roles ni planes que leer: nadie tiene ningún permiso ni derecho, y los flags están apagados.
            services.RemoveAll<IPermissionResolver>();
            services.AddSingleton<IPermissionResolver>(new InMemoryAccess());
            services.RemoveAll<IEntitlements>();
            services.AddSingleton<IEntitlements>(new InMemoryAccess());
            services.RemoveAll<IFeatureFlags>();
            services.AddSingleton<IFeatureFlags>(Flags);
            services.RemoveAll<ISecurityLog>();
            services.AddSingleton<ISecurityLog>(SecurityLog);
            // Mensajería sin PostgreSQL ni RabbitMQ; el outbox real se prueba en Messaging/.
            services.DisableAllWolverineMessagePersistence();
            services.DisableAllExternalWolverineTransports();
            ConfigureTestServices(services);
        });
    }

    /// <summary>Servicios adicionales de una fábrica derivada (se aplican después de los de la Api).</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }
}

/// <summary>Sustituto de las fichas de usuario (módulo de identidad) para las pruebas de Api sin base de datos.</summary>
public sealed class InMemoryTenantUsers : ITenantUserResolver
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, TenantUserResolution> _overrides = new();

    public void MarkNotRegistered(Guid subject) => _overrides[subject] = TenantUserResolution.NotRegistered;

    public void MarkBlocked(Guid subject) => _overrides[subject] = TenantUserResolution.Blocked;

    public Task<TenantUserResolution> ResolveAsync(TokenIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return Task.FromResult(_overrides.TryGetValue(identity.Subject, out var resolution)
            ? resolution
            : TenantUserResolution.Allowed(new TenantUser(
                identity.Subject, identity.Subject, "usuario@example.test", "Usuario Prueba", "es-CO", "America/Bogota", IsAdministrator: false)));
    }
}

public sealed class InMemorySecurityLog : ISecurityLog
{
    public System.Collections.Concurrent.ConcurrentQueue<SecurityEvent> Events { get; } = new();

    public Task WriteAsync(SecurityEvent securityEvent)
    {
        Events.Enqueue(securityEvent);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sustituto del catálogo de tenants para las pruebas de Api sin base de datos: todo tenant es activo (sobre un shard
/// inexistente que estas pruebas no abren) salvo los marcados como inexistentes o inactivos.
/// </summary>
public sealed class InMemoryTenantCatalog : ITenantShardResolver
{
    private static readonly TenantShard UnusedShard =
        new("test_shard", "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused", TenantDatabaseKind.Shared);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, TenantResolution> _overrides = new();

    public void MarkNotFound(Guid tenantId) => _overrides[tenantId] = TenantResolution.NotFound;

    public void MarkInactive(Guid tenantId) => _overrides[tenantId] = TenantResolution.Inactive;

    public ValueTask<TenantResolution> ResolveAsync(Guid tenantId, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_overrides.TryGetValue(tenantId, out var resolution) ? resolution : TenantResolution.Active(UnusedShard));
}
