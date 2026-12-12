using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;

namespace Erp.Modules.Identity.Application.Access;

/// <summary>
/// Impide la escalada: quien administra roles sin ser administrador no puede dar más de lo que tiene (permisos, alcance y
/// límites) ni cambiar su propio acceso.
/// </summary>
internal sealed class AccessDelegation(
    IUserContext current, IEffectiveAccessReader access, PermissionCatalog catalog, IScopeResolver scopes)
{
    public TenantUser User => current.User ?? throw new InvalidOperationException("La petición no tiene usuario del tenant.");

    public Task<EffectiveAccess> GetOwnAccessAsync(CancellationToken cancellationToken) =>
        access.GetAsync(User.Subject, cancellationToken);

    /// <summary>Si <paramref name="own"/> cubre todo lo que concede <paramref name="granted"/>.</summary>
    public async Task<bool> CoversAsync(EffectiveAccess own, AssignedRole granted, CancellationToken cancellationToken)
    {
        if (own.IsAdministrator)
        {
            return true;
        }

        IReadOnlyCollection<DataScopeRef> containing =
            granted.Scope is { } scope ? await scopes.GetContainingAsync(scope, cancellationToken) : [];
        var mine = own.Expand(catalog).ToLookup(g => g.Permission, StringComparer.Ordinal);
        return granted.Expand(catalog).All(wanted => mine[wanted.Permission].Any(g =>
            (g.Scope is not { } limitedTo || containing.Contains(limitedTo)) && LimitsCover(g.Limits, wanted.Limits)));
    }

    private static bool LimitsCover(IReadOnlyDictionary<string, LimitValue>? own, IReadOnlyDictionary<string, LimitValue>? granted) =>
        own is null || own.All(limit => granted is not null && granted.TryGetValue(limit.Key, out var value) && limit.Value.Allows(value));
}
