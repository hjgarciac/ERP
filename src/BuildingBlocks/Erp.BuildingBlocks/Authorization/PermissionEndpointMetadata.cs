using Microsoft.AspNetCore.Authorization;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>Requisito de autorización: el usuario tiene <see cref="Permission"/> (y su plan y alcance lo permiten).</summary>
public sealed record PermissionRequirement(
    string Permission, DataScopeKind? ScopeKind, string? ScopeRouteParameter, bool AnyScope = false)
    : IAuthorizationRequirement;

/// <summary>
/// Metadato de endpoint: exige un permiso además de la política por defecto (usuario con tenant). Si declara
/// alcance, el id de la empresa/sucursal/almacén se toma del parámetro de ruta <see cref="ScopeRouteParameter"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute, IAuthorizationRequirementData
{
    public RequirePermissionAttribute(string permission)
    {
        if (!PermissionDefinition.IsValidName(permission))
        {
            throw new ArgumentException($"Permiso '{permission}' inválido: debe ser modulo.recurso.accion.", nameof(permission));
        }

        Permission = permission;
    }

    public string Permission { get; }

    public DataScopeKind? ScopeKind { get; init; }

    public string? ScopeRouteParameter { get; init; }

    /// <summary>Basta con tener el permiso en algún alcance: el endpoint filtra los datos (<see cref="IAccessControl"/>).</summary>
    public bool AnyScope { get; init; }

    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return new PermissionRequirement(Permission, ScopeKind, ScopeRouteParameter, AnyScope);
    }
}

/// <summary>
/// Excepción explícita a la regla "todo endpoint de <c>/api</c> exige un permiso". Obliga a dejar escrito el motivo;
/// la política por defecto (usuario autenticado con tenant) sigue aplicando salvo <c>AllowAnonymous</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class AllowWithoutPermissionAttribute : Attribute
{
    public AllowWithoutPermissionAttribute(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Reason = reason;
    }

    public string Reason { get; }
}
