using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Identity.Application.Access;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Identity.Endpoints;

internal static class RoleEndpoints
{
    public const string CatalogRoute = "/api/v1/identity/permissions";
    public const string RolesRoute = "/api/v1/identity/roles";
    public const string SegregationRoute = "/api/v1/identity/segregation-rules";

    public static IEndpointRouteBuilder MapRoleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(CatalogRoute, GetCatalogAsync)
            .RequirePermission(IdentityPermissions.RolesRead).WithTags("Roles").WithName("GetAccessCatalog");

        var roles = endpoints.MapGroup(RolesRoute).WithTags("Roles");
        roles.MapGet("/", ListRolesAsync).RequirePermission(IdentityPermissions.RolesRead).WithName("ListRoles");
        roles.MapGet("/predefined", ListPredefined).RequirePermission(IdentityPermissions.RolesRead).WithName("ListPredefinedRoles");
        roles.MapGet("/{roleId:guid}", GetRoleAsync).RequirePermission(IdentityPermissions.RolesRead).WithName("GetRole");
        roles.MapPost("/", CreateRoleAsync)
            .RequirePermission(IdentityPermissions.RolesManage)
            .RequireIdempotency<CreateRoleRequest>()
            .WithValidation<CreateRoleRequest>()
            .WithName("CreateRole");
        roles.MapPut("/{roleId:guid}", UpdateRoleAsync)
            .RequirePermission(IdentityPermissions.RolesManage)
            .RequireIdempotency<UpdateRoleRequest>()
            .WithValidation<UpdateRoleRequest>()
            .WithName("UpdateRole");
        roles.MapDelete("/{roleId:guid}", DeleteRoleAsync)
            .RequirePermission(IdentityPermissions.RolesManage).RequireIdempotency<NoBody>().WithName("DeleteRole");

        var assignments = endpoints.MapGroup(IdentityEndpoints.UsersRoute + "/{userId:guid}/roles").WithTags("Roles");
        assignments.MapGet("/", ListAssignmentsAsync).RequirePermission(IdentityPermissions.RolesRead).WithName("ListUserRoles");
        assignments.MapPost("/", AssignRoleAsync)
            .RequirePermission(IdentityPermissions.RolesAssign)
            .RequireIdempotency<AssignRoleRequest>()
            .WithValidation<AssignRoleRequest>()
            .WithName("AssignUserRole");
        assignments.MapDelete("/{assignmentId:guid}", UnassignRoleAsync)
            .RequirePermission(IdentityPermissions.RolesAssign).RequireIdempotency<NoBody>().WithName("UnassignUserRole");

        var segregation = endpoints.MapGroup(SegregationRoute).WithTags("Security policy");
        segregation.MapGet("/", ListSegregationAsync).RequirePermission(IdentityPermissions.PolicyRead).WithName("ListSegregationRules");
        segregation.MapPut("/{resourceType}", UpdateSegregationAsync)
            .RequirePermission(IdentityPermissions.PolicyManage)
            .RequireIdempotency<UpdateSegregationRuleRequest>()
            .WithValidation<UpdateSegregationRuleRequest>()
            .WithName("UpdateSegregationRule");
        return endpoints;
    }

    private static async Task<Ok<AccessCatalogResponse>> GetCatalogAsync(
        PermissionCatalog permissions, LimitCatalog limits, IPlanEntitlements plans, ITenantContext tenant, CancellationToken cancellationToken)
    {
        var features = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var feature in permissions.All.Select(p => p.PlanFeature).Distinct(StringComparer.Ordinal))
        {
            features[feature] = await plans.HasFeatureAsync(tenant.TenantId!.Value, feature, cancellationToken);
        }

        return TypedResults.Ok(new AccessCatalogResponse(
            [.. permissions.All.OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new PermissionResponse(p.Name, p.Module, p.DescriptionKey, features[p.PlanFeature], p.AdministersTenant))],
            [.. limits.All.Select(LimitDefinitionResponse.From)]));
    }

    private static async Task<Ok<CursorPage<RoleSummaryResponse>>> ListRolesAsync(
        string? search, [AsParameters] PageRequest page, RoleQueries queries, PermissionCatalog catalog, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListAsync(search, page, cancellationToken))
            .Map(r => new RoleSummaryResponse(r.Id, null, r.Name, r.Description, Declared(r, catalog).Count)));

    private static Ok<PredefinedRolesResponse> ListPredefined(PermissionCatalog catalog) =>
        TypedResults.Ok(new PredefinedRolesResponse(
            [.. PredefinedRoles.All.Select(r => new RoleSummaryResponse(r.Key, r.Value, r.Value, null, PermissionsOf(r.Value, catalog).Count))]));

    private static async Task<Results<Ok<RoleResponse>, ProblemHttpResult>> GetRoleAsync(
        Guid roleId, IRoleRepository roles, PermissionCatalog catalog, CancellationToken cancellationToken)
    {
        if (PredefinedRoles.FindKey(roleId) is { } key)
        {
            return TypedResults.Ok(new RoleResponse(roleId, key, key, null, PermissionsOf(key, catalog), [], 0));
        }

        return await roles.FindAsync(roleId, cancellationToken) is { } role
            ? TypedResults.Ok(ToResponse(role, roles, catalog))
            : RoleErrors.NotFound.ToTypedProblem();
    }

    private static async Task<Results<Created<RoleResponse>, ProblemHttpResult>> CreateRoleAsync(
        CreateRoleRequest request, RoleAdministration administration, IRoleRepository roles, PermissionCatalog catalog, CancellationToken cancellationToken)
    {
        var result = await administration.CreateAsync(
            new RoleContent(request.Name, request.Description, request.Permissions!, ToLimits(request.Limits)), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{RolesRoute}/{result.Value.Id}", ToResponse(result.Value, roles, catalog))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<RoleResponse>, ProblemHttpResult>> UpdateRoleAsync(
        Guid roleId, UpdateRoleRequest request, RoleAdministration administration, IRoleRepository roles, PermissionCatalog catalog,
        CancellationToken cancellationToken)
    {
        var result = await administration.UpdateAsync(
            roleId,
            new RoleContent(request.Name, request.Description, request.Permissions!, ToLimits(request.Limits)),
            request.Version!.Value,
            cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ToResponse(result.Value, roles, catalog)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteRoleAsync(
        Guid roleId, RoleAdministration administration, CancellationToken cancellationToken) =>
        ToNoContent(await administration.DeleteAsync(roleId, cancellationToken));

    private static async Task<Results<Ok<UserRoleListResponse>, ProblemHttpResult>> ListAssignmentsAsync(
        Guid userId, RoleAssignments assignments, CancellationToken cancellationToken)
    {
        var result = await assignments.ListAsync(userId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(new UserRoleListResponse([.. result.Value.Select(UserRoleResponse.From)]))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Created<UserRoleResponse>, ProblemHttpResult>> AssignRoleAsync(
        Guid userId, AssignRoleRequest request, RoleAssignments assignments, CancellationToken cancellationToken)
    {
        DataScopeRef? scope = ScopeKinds.TryParse(request.ScopeKind) is { } kind ? new DataScopeRef(kind, request.ScopeId!.Value) : null;
        var result = await assignments.AssignAsync(userId, request.RoleId!.Value, scope, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{IdentityEndpoints.UsersRoute}/{userId}/roles", UserRoleResponse.From(result.Value))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> UnassignRoleAsync(
        Guid userId, Guid assignmentId, RoleAssignments assignments, CancellationToken cancellationToken) =>
        ToNoContent(await assignments.UnassignAsync(userId, assignmentId, cancellationToken));

    private static async Task<Ok<SegregationRulesResponse>> ListSegregationAsync(
        SegregationRules rules, CancellationToken cancellationToken) =>
        TypedResults.Ok(new SegregationRulesResponse([.. (await rules.ListAsync(cancellationToken)).Select(SegregationRuleResponse.From)]));

    private static async Task<Results<Ok<SegregationRuleResponse>, ProblemHttpResult>> UpdateSegregationAsync(
        string resourceType, UpdateSegregationRuleRequest request, SegregationRules rules, CancellationToken cancellationToken)
    {
        var result = await rules.EnforceAsync(resourceType, request.Enforced!.Value, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(SegregationRuleResponse.From(result.Value)) : result.Error.ToTypedProblem();
    }

    private static RoleResponse ToResponse(Role role, IRoleRepository roles, PermissionCatalog catalog) => new(
        role.Id,
        null,
        role.Name,
        role.Description,
        Declared(role, catalog),
        [.. role.Limits.OrderBy(l => l.LimitKey, StringComparer.Ordinal).Select(l => new RoleLimitDto(l.LimitKey, l.MaximumValue, l.Currency))],
        roles.GetVersion(role));

    /// <summary>Sin los retirados: no conceden nada y volver a enviarlos al guardar daría error.</summary>
    private static List<string> Declared(Role role, PermissionCatalog catalog) =>
        [.. role.Permissions.Select(p => p.PermissionCode).Where(p => catalog.TryGet(p, out _)).Order(StringComparer.Ordinal)];

    private static List<string> PermissionsOf(string templateKey, PermissionCatalog catalog) =>
        [.. catalog.All.Where(p => DefaultRoles.Includes(templateKey, p)).Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static Dictionary<string, LimitValue> ToLimits(IReadOnlyList<RoleLimitDto>? limits) =>
        limits?.ToDictionary(l => l.Key!, l => new LimitValue(l.Maximum!.Value, l.Currency), StringComparer.Ordinal) ?? [];

    private static Results<NoContent, ProblemHttpResult> ToNoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
}
