using System.ComponentModel.DataAnnotations;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authorization;
using Erp.BuildingBlocks.Hosting.Errors;
using Erp.BuildingBlocks.Hosting.Health;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Erp.BuildingBlocks.Hosting.Authentication;

public static class AuthenticationExtensions
{
    /// <summary>
    /// Política por defecto y de reserva: usuario autenticado con <c>sub</c> y <c>tenant_id</c> UUID.
    /// Todo endpoint la exige salvo que declare otra cosa (p. ej. <c>AllowAnonymous</c> en las sondas de salud).
    /// </summary>
    public const string TenantUserPolicy = "tenant-user";

    /// <summary>Códigos de error estables de las respuestas 401/403 (ProblemDetails, extensión <c>code</c>).</summary>
    public const string UnauthenticatedCode = "auth.unauthenticated";

    public const string ForbiddenCode = "auth.forbidden";

    private static readonly TimeSpan HealthCheckTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Autenticación JWT Bearer contra Keycloak (sección <see cref="KeycloakOptions.SectionName"/>), política por
    /// defecto <see cref="TenantUserPolicy"/>, tenant y usuario tomados del token, y check de Keycloak en
    /// <c>/health/ready</c>. Reemplaza las implementaciones sin HTTP de <see cref="ITenantContext"/> e
    /// <see cref="ICurrentUser"/>, sin importar si los módulos se registraron antes o después.
    /// </summary>
    public static IServiceCollection AddErpAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(KeycloakOptions.SectionName);
        var keycloak = section.Get<KeycloakOptions>() ?? new KeycloakOptions();
        ValidateOrThrow(keycloak);
        var issuer = keycloak.Authority.TrimEnd('/');

        services.AddOptions<KeycloakOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddHttpContextAccessor();
        // El tenant lo fija TenantResolutionMiddleware (UseErpTenantResolution) desde el claim, validado en el catálogo.
        services.AddErpTenancy(configuration);
        services.RemoveAll<ICurrentUser>();
        services.AddScoped<ICurrentUser, ClaimsCurrentUser>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt =>
            {
                jwt.Authority = issuer;
                jwt.Audience = keycloak.Audience;
                jwt.RequireHttpsMetadata = keycloak.RequireHttpsMetadata;
                // Claims con sus nombres OIDC (sub, tenant_id), sin traducir a los URIs de WS-Federation.
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = issuer,
                    ValidateAudience = true,
                    ValidAudience = keycloak.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ValidateIssuerSigningKey = true,
                    // Keycloak firma con RS256; se rechaza cualquier otro algoritmo (incluido "none").
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ErpClaims.Username,
                };
                jwt.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (context.SecurityToken is not JsonWebToken token || !HasShortLifetime(token, keycloak.MaxAccessTokenLifetime))
                        {
                            context.Fail("El access token no declara emisión o dura más de lo permitido.");
                        }

                        return Task.CompletedTask;
                    },
                    OnChallenge = WriteUnauthorizedAsync,
                    OnForbidden = context => ErpProblems.WriteAsync(
                        context.HttpContext,
                        StatusCodes.Status403Forbidden,
                        "Acceso denegado.",
                        ForbiddenCode),
                };
            });

        var tenantUser = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                ErpClaims.ReadGuid(context.User, ErpClaims.Subject) is not null &&
                ErpClaims.ReadGuid(context.User, ErpClaims.TenantId) is not null)
            .Build();
        // Operadores de la plataforma: rol de realm, sin exigir tenant (los endpoints declaran AllowWithoutTenant).
        var platformSuperAdmin = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context =>
                ErpClaims.ReadGuid(context.User, ErpClaims.Subject) is not null &&
                ErpClaims.HasRealmRole(context.User, PlatformPolicies.SuperAdminRole))
            .Build();
        services.AddAuthorizationBuilder()
            .AddPolicy(PlatformPolicies.SuperAdmin, platformSuperAdmin)
            .AddPolicy(TenantUserPolicy, tenantUser)
            .SetDefaultPolicy(tenantUser)
            .SetFallbackPolicy(tenantUser);

        // Permiso modulo.recurso.accion + derecho del plan + alcance de datos. Las asignaciones las resuelve el
        // módulo de identidad (IPermissionResolver) y los derechos el de plataforma (IEntitlements); sin ellos se niega todo.
        services.AddErpAccessControl();
        services.AddErpFeatureFlags();
        services.TryAddScoped<IPermissionResolver, FailClosedAccess>();
        services.TryAddScoped<ITenantUserResolver, FailClosedAccess>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.RemoveAll<IAuthorizationMiddlewareResultHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ErpAuthorizationResultHandler>();

        var discoveryUrl = $"{issuer}/.well-known/openid-configuration";
        services.AddHttpClient(KeycloakHealthCheck.HttpClientName, client => client.Timeout = HealthCheckTimeout);
        services.AddHealthChecks().Add(new HealthCheckRegistration(
            "keycloak",
            serviceProvider => new KeycloakHealthCheck(serviceProvider.GetRequiredService<IHttpClientFactory>(), discoveryUrl),
            HealthStatus.Unhealthy,
            [HealthCheckExtensions.ReadyTag],
            HealthCheckTimeout));

        return services;
    }

    /// <summary>
    /// <c>GET /api/v1/me</c>: usuario y tenant que la Api resolvió del token. Lo usa el frontend tras el login y
    /// sirve para comprobar la configuración de Keycloak.
    /// </summary>
    public static IEndpointRouteBuilder MapErpIdentityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // TypedResults: el tipo de respuesta queda en la metadata y el documento OpenAPI lo describe.
        endpoints.MapGet("/api/v1/me", async (
                HttpContext http, ICurrentUser current, ITenantContext tenant, IUserContext context,
                PermissionCatalog catalog, IPermissionResolver permissions, IEntitlements entitlements, IFeatureFlags flags) =>
                TypedResults.Ok(await DescribeAsync(http, current, tenant, context, catalog, permissions, entitlements, flags)))
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .RequireAuthorization(TenantUserPolicy)
            .AllowWithoutPermission("Identidad del propio usuario: no expone datos de negocio.")
            .WithTags("Identity")
            .WithName("GetCurrentIdentity");
        return endpoints;
    }

    private static bool HasShortLifetime(JsonWebToken token, TimeSpan maximum) =>
        token.IssuedAt != DateTime.MinValue && token.ValidTo - token.IssuedAt <= maximum;

    private static async Task<CurrentIdentity> DescribeAsync(
        HttpContext http, ICurrentUser current, ITenantContext tenant, IUserContext context,
        PermissionCatalog catalog, IPermissionResolver permissions, IEntitlements entitlements, IFeatureFlags flags)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("La política exige tenant_id.");
        var user = context.User ?? throw new InvalidOperationException("El middleware de acceso exige un usuario registrado.");
        var licensed = await entitlements.GetAsync(tenantId, http.RequestAborted);
        var usable = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var grant in await permissions.GetGrantsAsync(tenantId, current.UserId, http.RequestAborted))
        {
            if (catalog.TryGet(grant.Permission, out var definition) && definition.MissingEntitlement(licensed) is null)
            {
                usable.Add(grant.Permission);
            }
        }

        return new CurrentIdentity(
            current.UserId,
            tenantId,
            http.User.Identity?.Name,
            user.Email,
            user.DisplayName,
            user.Language,
            user.TimeZone,
            [.. usable],
            [.. licensed.Modules.Order(StringComparer.Ordinal)],
            [.. licensed.Features.Order(StringComparer.Ordinal)],
            [.. (await flags.GetEnabledAsync(tenantId, http.RequestAborted)).Order(StringComparer.Ordinal)]);
    }

    private static async Task WriteUnauthorizedAsync(JwtBearerChallengeContext context)
    {
        // Se conserva el header estándar (RFC 6750) sin la descripción del error, que podría orientar a un atacante.
        context.HandleResponse();
        context.Response.Headers.WWWAuthenticate = context.Error is null
            ? JwtBearerDefaults.AuthenticationScheme
            : $"{JwtBearerDefaults.AuthenticationScheme} error=\"{context.Error}\"";
        await ErpProblems.WriteAsync(context.HttpContext, StatusCodes.Status401Unauthorized, "Se requiere autenticación.", UnauthenticatedCode);
    }

    private static void ValidateOrThrow(KeycloakOptions options)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true))
        {
            throw new InvalidOperationException(
                $"Configuración '{KeycloakOptions.SectionName}' inválida: " +
                string.Join(" ", results.Select(r => r.ErrorMessage)) +
                " (appsettings o variables Authentication__Authority / Authentication__Audience).");
        }
    }
}

/// <summary>
/// Respuesta de <c>GET /api/v1/me</c>. <paramref name="Permissions"/>, <paramref name="Modules"/>, <paramref name="Features"/> y
/// <paramref name="Flags"/> sirven a la UI para ocultar lo que no se puede usar; la Api lo vuelve a comprobar en cada petición.
/// </summary>
public sealed record CurrentIdentity(
    Guid UserId,
    Guid TenantId,
    string? Username,
    string Email,
    string DisplayName,
    string Language,
    string TimeZone,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Features,
    IReadOnlyList<string> Flags);
