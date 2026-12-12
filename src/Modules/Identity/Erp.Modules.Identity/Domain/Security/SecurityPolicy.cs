using Erp.SharedKernel.Domain;

namespace Erp.Modules.Identity.Domain.Security;

/// <summary>Política de seguridad del tenant. Hay una sola: su id es fijo y la PK <c>(tenant_id, id)</c> impide otra.</summary>
public sealed class SecurityPolicy : TenantOwnedAggregateRoot<Guid>
{
    public static readonly Guid SingletonId = new("00000000-0000-0000-0000-000000000001");

    private readonly List<Guid> _mfaRequiredRoleIds = [];

    private SecurityPolicy(Guid id)
        : base(id)
    {
    }

    /// <summary>Todos los usuarios del tenant deben usar segundo factor.</summary>
    public bool MfaRequired { get; private set; }

    /// <summary>
    /// Roles que lo exigen aunque el tenant no. La API aún no permite fijarlos, así que la lista está vacía. Al exponerla,
    /// asignar o quitar uno de estos roles debe publicar <c>UserChanged</c> para que la cuenta lo refleje.
    /// </summary>
    public IReadOnlyList<Guid> MfaRequiredRoleIds => _mfaRequiredRoleIds;

    /// <summary>La de un tenant que aún no configuró nada: segundo factor opcional.</summary>
    public static SecurityPolicy CreateDefault() => new(SingletonId);

    public bool RequiresMfaFor(IReadOnlyCollection<Guid> roleIds)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        return MfaRequired || _mfaRequiredRoleIds.Exists(roleIds.Contains);
    }

    /// <summary>Devuelve si hubo cambio.</summary>
    public bool RequireMfa(bool required)
    {
        var changed = MfaRequired != required;
        MfaRequired = required;
        return changed;
    }

    public void RequireMfaForRoles(IEnumerable<Guid> roleIds)
    {
        ArgumentNullException.ThrowIfNull(roleIds);
        var distinct = roleIds.Distinct().ToList();
        _mfaRequiredRoleIds.Clear();
        _mfaRequiredRoleIds.AddRange(distinct);
    }
}
