using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Modules;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Application.Events;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Security;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Endpoints;
using Erp.Modules.Identity.Infrastructure;
using Erp.Modules.Identity.Infrastructure.Keycloak;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Identity;

/// <summary>Usuarios del tenant, sus roles y permisos, su política de seguridad y sus sesiones, sobre Keycloak (ADR-0006).</summary>
public sealed class IdentityModule : IModule
{
    public const string ModuleName = "identity";

    /// <summary>Funcionalidad del plan que habilita el módulo.</summary>
    public const string PlanFeature = "identity";

    public string Name => ModuleName;

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(IdentityOptions.SectionName);
        services.AddOptions<IdentityOptions>().Bind(section).ValidateDataAnnotations().ValidateOnStart();
        services.AddModuleDbContext<IdentityDbContext>(configuration);
        services.AddMemoryCache();

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ISecurityPolicyRepository, SecurityPolicyRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<ISegregationRuleRepository, SegregationRuleRepository>();
        services.AddScoped<UserQueries>();
        services.AddScoped<RoleQueries>();
        services.AddScoped<UserAdministration>();
        services.AddScoped<UserProfile>();
        services.AddScoped<UserSessions>();
        services.AddScoped<SecurityPolicies>();
        services.AddScoped<IIdentityUsersApi, IdentityUsersApi>();

        services.AddScoped<TenantUserResolver>();
        services.AddScoped<ITenantUserResolver>(sp => sp.GetRequiredService<TenantUserResolver>());
        services.AddScoped<IUserAccessCache>(sp => sp.GetRequiredService<TenantUserResolver>());

        services.AddScoped<EffectivePermissions>();
        services.AddScoped<IPermissionResolver>(sp => sp.GetRequiredService<EffectivePermissions>());
        services.AddScoped<IEffectiveAccessReader>(sp => sp.GetRequiredService<EffectivePermissions>());
        services.AddScoped<IUserRoleReader>(sp => sp.GetRequiredService<EffectivePermissions>());
        services.AddSingleton<IEffectiveAccessCache, EffectiveAccessCache>();
        services.AddScoped<AccessDelegation>();
        services.AddScoped<RoleAdministration>();
        services.AddScoped<RoleAssignments>();
        services.AddScoped<SegregationRules>();
        services.AddScoped<ISegregationRules>(sp => sp.GetRequiredService<SegregationRules>());
        services.AddScoped<IPermissionCatalogSync, PermissionCatalogSync>();
        services.AddHostedService<PermissionCatalogSyncService>();

        services.AddHttpClient(KeycloakAdminClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<KeycloakAdminClient>();
        services.AddSingleton<IIdentityProvider, KeycloakIdentityProvider>();
        services.AddSingleton<IUserSynchronizer, UserSynchronizer>();

        if (section.GetSection(nameof(IdentityOptions.EventImport)).GetValue<bool>(nameof(IdentityOptions.EventImportSettings.Enabled)))
        {
            services.AddSingleton<SecurityEventImport>();
            services.AddHostedService<SecurityEventPolling>();
        }

        services.AddPermissions(
            Name,
            Permission(IdentityPermissions.UsersRead),
            Permission(IdentityPermissions.UsersInvite),
            Permission(IdentityPermissions.UsersManage),
            Permission(IdentityPermissions.RolesRead),
            Permission(IdentityPermissions.RolesManage),
            Permission(IdentityPermissions.RolesAssign),
            Permission(IdentityPermissions.SessionsRead),
            Permission(IdentityPermissions.SessionsRevoke),
            Permission(IdentityPermissions.PolicyRead),
            Permission(IdentityPermissions.PolicyManage));
        services.AddMenuItems(
            Name,
            typeof(IdentityModule).Assembly,
            new MenuItemDefinition("identity.users", 10, "users")
            {
                Parent = MenuSections.Administration, Route = "/admin/users", Permission = IdentityPermissions.UsersRead,
            },
            new MenuItemDefinition("identity.roles", 20, "key-round")
            {
                Parent = MenuSections.Administration, Route = "/admin/roles", Permission = IdentityPermissions.RolesRead,
            },
            new MenuItemDefinition("identity.security", 30, "shield-check")
            {
                Parent = MenuSections.Administration, Route = "/admin/security", Permission = IdentityPermissions.PolicyRead,
            },
            new MenuItemDefinition("identity.profile", 10, "user-round") { Parent = MenuSections.Account, Route = "/account/profile" },
            new MenuItemDefinition("identity.sessions", 20, "monitor-smartphone")
            {
                Parent = MenuSections.Account, Route = "/account/sessions",
            });
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints.MapIdentityEndpoints().MapRoleEndpoints();

    private static PermissionDefinition Permission(string name) =>
        new(name, "permissions." + name, PlanFeature) { AdministersTenant = true };
}
