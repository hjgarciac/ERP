using Erp.BuildingBlocks.Authorization;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Domain.Roles;

/// <summary>Rol definido por el tenant: un conjunto de permisos y de restricciones de valor.</summary>
public sealed class Role : TenantOwnedAggregateRoot<Guid>
{
    private readonly List<RolePermission> _permissions = [];
    private readonly List<RoleLimit> _limits = [];

    private Role(Guid id, string name, string? description, string? templateKey)
        : base(id)
    {
        Name = name;
        Description = description;
        TemplateKey = templateKey;
    }

    /// <summary>Único en el tenant. En un rol predefinido es su clave: el nombre visible se traduce.</summary>
    public string Name { get; private set; }

    public string? Description { get; private set; }

    /// <summary>
    /// Solo en las filas de los roles predefinidos, que existen para que las asignaciones las referencien y no tienen
    /// permisos guardados (<see cref="PredefinedRoles"/>).
    /// </summary>
    public string? TemplateKey { get; private set; }

    public IReadOnlyList<RolePermission> Permissions => _permissions;

    public IReadOnlyList<RoleLimit> Limits => _limits;

    public static Result<Role> Create(
        string? name, string? description, IReadOnlyCollection<string> permissions, IReadOnlyDictionary<string, LimitValue> limits)
    {
        var role = new Role(Guid.CreateVersion7(), string.Empty, null, null);
        var updated = role.Update(name, description, permissions, limits);
        return updated.IsSuccess ? Result.Success(role) : Result.Failure<Role>(updated.Error);
    }

    /// <summary>Reemplaza todo el contenido. Quien llama ya comprobó permisos y restricciones contra los catálogos.</summary>
    public Result Update(
        string? name, string? description, IReadOnlyCollection<string> permissions, IReadOnlyDictionary<string, LimitValue> limits)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(limits);
        if (TemplateKey is not null)
        {
            return Result.Failure(RoleErrors.Predefined);
        }

        name = name?.Trim();
        if (name is not { Length: > 0 and <= RoleErrors.NameMaxLength })
        {
            return Result.Failure(RoleErrors.NameInvalid);
        }

        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (description?.Length > RoleErrors.DescriptionMaxLength)
        {
            return Result.Failure(RoleErrors.DescriptionTooLong);
        }

        Name = name;
        Description = description;
        _permissions.RemoveAll(p => !permissions.Contains(p.PermissionCode));
        _permissions.AddRange(permissions.Distinct().Except(_permissions.Select(p => p.PermissionCode)).ToList()
            .ConvertAll(code => new RolePermission(Id, code)));
        _limits.RemoveAll(l => !limits.ContainsKey(l.LimitKey));
        foreach (var (key, value) in limits)
        {
            if (_limits.Find(l => l.LimitKey == key) is { } existing)
            {
                existing.Change(value);
            }
            else
            {
                _limits.Add(new RoleLimit(Id, key, value));
            }
        }

        return Result.Success();
    }
}

#pragma warning disable CA1711 // "Permission" es el término del dominio, no un permiso de CAS de .NET.
public sealed class RolePermission : ITenantOwned
#pragma warning restore CA1711
{
    internal RolePermission(Guid roleId, string permissionCode)
    {
        RoleId = roleId;
        PermissionCode = permissionCode;
    }

    public Guid TenantId { get; private set; }

    public Guid RoleId { get; private set; }

    public string PermissionCode { get; private set; }
}

/// <summary>Restricción de valor de un rol: clave y valor tipado (<see cref="LimitKind"/> la da el catálogo).</summary>
public sealed class RoleLimit : ITenantOwned
{
    internal RoleLimit(Guid roleId, string limitKey, LimitValue value)
        : this(roleId, limitKey)
    {
        Change(value);
    }

    private RoleLimit(Guid roleId, string limitKey)
    {
        RoleId = roleId;
        LimitKey = limitKey;
    }

    public Guid TenantId { get; private set; }

    public Guid RoleId { get; private set; }

    public string LimitKey { get; private set; }

    public decimal MaximumValue { get; private set; }

    /// <summary>ISO 4217; solo en importes.</summary>
    public string? Currency { get; private set; }

    public LimitValue Value => new(MaximumValue, Currency);

    internal void Change(LimitValue value) => (MaximumValue, Currency) = (value.Maximum, value.Currency);
}
