using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Comprobaciones que dependen de los datos, para el usuario actual. <c>RequirePermission</c> en el endpoint cubre lo que
/// se sabe por la ruta; esto, lo que solo se sabe al leer el recurso o el body (su sucursal, su importe).
/// </summary>
public interface IAccessControl
{
    /// <summary>
    /// Empresas, sucursales o almacenes donde el usuario tiene el permiso, para filtrar una lista con
    /// <c>WhereInScope</c>. Sin el permiso, ninguna.
    /// </summary>
    Task<AllowedScopes> GetAllowedScopesAsync(string permission, DataScopeKind kind, CancellationToken cancellationToken);

    /// <summary>Si puede usar el permiso sobre un alcance concreto (<c>null</c> = todo el tenant).</summary>
    Task<Result> AuthorizeAsync(string permission, DataScopeRef? scope, CancellationToken cancellationToken);

    /// <summary>
    /// Como <see cref="AuthorizeAsync"/> y, además, que el valor quepa en la restricción <paramref name="limitKey"/> de
    /// alguna de las asignaciones que le dan ese permiso en ese alcance.
    /// </summary>
    Task<Result> AuthorizeValueAsync(
        string permission, DataScopeRef? scope, string limitKey, LimitValue value, CancellationToken cancellationToken);
}

/// <summary>Sobre qué datos se pide un permiso.</summary>
public readonly record struct ScopeDemand
{
    /// <summary>Todo el tenant: un permiso limitado a un alcance no basta.</summary>
    public static readonly ScopeDemand WholeTenant;

    /// <summary>Basta con tenerlo en algún alcance; quien lo pide filtra los datos.</summary>
    public static readonly ScopeDemand Anywhere = new() { Any = true };

    public bool Any { get; private init; }

    public DataScopeRef? Scope { get; private init; }

    public static ScopeDemand On(DataScopeRef? scope) => new() { Scope = scope };
}

/// <summary>Plan ∩ rol ∩ alcance. La única evaluación: la usan los endpoints y <see cref="IAccessControl"/>.</summary>
public sealed class PermissionEvaluator(
    PermissionCatalog catalog, IPermissionResolver permissions, IEntitlements entitlements, IScopeResolver scopes)
{
    /// <summary>Concesiones que cubren lo pedido, o el motivo de la denegación si no hay ninguna.</summary>
    public async Task<Result<IReadOnlyList<PermissionGrant>>> EvaluateAsync(
        Guid tenantId, Guid userId, string permission, ScopeDemand demand, CancellationToken cancellationToken)
    {
        if (!catalog.TryGet(permission, out var definition))
        {
            throw new InvalidOperationException($"Ningún módulo declaró el permiso '{permission}'.");
        }

        if (definition.MissingEntitlement(await entitlements.GetAsync(tenantId, cancellationToken)) is { } missing)
        {
            return Result.Failure<IReadOnlyList<PermissionGrant>>(missing);
        }

        var grants = (await permissions.GetGrantsAsync(tenantId, userId, cancellationToken))
            .Where(g => string.Equals(g.Permission, permission, StringComparison.Ordinal))
            .ToList();
        if (grants.Count == 0)
        {
            return Result.Failure<IReadOnlyList<PermissionGrant>>(AccessErrors.PermissionDenied);
        }

        if (!demand.Any)
        {
            IReadOnlyCollection<DataScopeRef> containing = demand.Scope is { } scope && grants.Exists(g => g.Scope is not null)
                ? await scopes.GetContainingAsync(scope, cancellationToken)
                : [];
            grants.RemoveAll(g => g.Scope is { } granted && !containing.Contains(granted));
        }

        return grants.Count > 0
            ? Result.Success<IReadOnlyList<PermissionGrant>>(grants)
            : Result.Failure<IReadOnlyList<PermissionGrant>>(AccessErrors.ScopeDenied);
    }
}

internal sealed class AccessControl(
    PermissionEvaluator evaluator, LimitCatalog limits, IScopeResolver scopes, ITenantContext tenant, ICurrentUser user)
    : IAccessControl
{
    public async Task<AllowedScopes> GetAllowedScopesAsync(string permission, DataScopeKind kind, CancellationToken cancellationToken)
    {
        var grants = await EvaluateAsync(permission, ScopeDemand.Anywhere, cancellationToken);
        if (grants.IsFailure)
        {
            return AllowedScopes.Nothing;
        }

        return grants.Value.Any(g => g.Scope is null)
            ? AllowedScopes.Everything
            : AllowedScopes.Only(await scopes.GetContainedAsync(
                [.. grants.Value.Select(g => g.Scope!.Value).Distinct()], kind, cancellationToken));
    }

    public async Task<Result> AuthorizeAsync(string permission, DataScopeRef? scope, CancellationToken cancellationToken)
    {
        var grants = await EvaluateAsync(permission, ScopeDemand.On(scope), cancellationToken);
        return grants.IsSuccess ? Result.Success() : Result.Failure(grants.Error);
    }

    public async Task<Result> AuthorizeValueAsync(
        string permission, DataScopeRef? scope, string limitKey, LimitValue value, CancellationToken cancellationToken)
    {
        if (limits.Find(limitKey) is null)
        {
            throw new InvalidOperationException($"Ningún módulo declaró la restricción '{limitKey}'.");
        }

        var grants = await EvaluateAsync(permission, ScopeDemand.On(scope), cancellationToken);
        if (grants.IsFailure)
        {
            return Result.Failure(grants.Error);
        }

        return grants.Value.Any(g => g.Limits is null || !g.Limits.TryGetValue(limitKey, out var limit) || limit.Allows(value))
            ? Result.Success()
            : Result.Failure(AccessErrors.LimitExceeded);
    }

    private Task<Result<IReadOnlyList<PermissionGrant>>> EvaluateAsync(
        string permission, ScopeDemand demand, CancellationToken cancellationToken) =>
        evaluator.EvaluateAsync(
            tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."),
            user.UserId, permission, demand, cancellationToken);
}
