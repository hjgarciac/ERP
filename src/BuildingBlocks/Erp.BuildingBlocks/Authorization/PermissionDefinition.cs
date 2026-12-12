using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Licensing;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Permiso que un módulo declara: nombre <c>modulo.recurso.accion</c>, clave de traducción de su descripción
/// (para la UI de roles) y funcionalidad del plan que el tenant debe tener contratada para usarlo.
/// </summary>
public sealed partial record PermissionDefinition
{
    public PermissionDefinition(string name, string descriptionKey, string planFeature)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException(
                $"Permiso '{name}' inválido: debe ser modulo.recurso.accion en minúsculas (a-z, 0-9, _).", nameof(name));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(descriptionKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(planFeature);
        Name = name;
        DescriptionKey = descriptionKey;
        PlanFeature = planFeature;
    }

    /// <summary>Nombre estable (contrato con la UI y los roles guardados): <c>modulo.recurso.accion</c>.</summary>
    public string Name { get; }

    /// <summary>Clave de traducción de la descripción visible (nunca texto literal).</summary>
    public string DescriptionKey { get; }

    /// <summary>
    /// Derecho del plan que habilita el permiso: el propio módulo o, si el permiso es de una funcionalidad fina (p. ej.
    /// <c>multi_warehouse</c>), el código de esta, que se exige además del módulo.
    /// </summary>
    public string PlanFeature { get; }

    /// <summary>Módulo dueño: primer segmento del nombre.</summary>
    public string Module => Name[..Name.IndexOf('.', StringComparison.Ordinal)];

    /// <summary>Último segmento del nombre.</summary>
    public string Action => Name[(Name.LastIndexOf('.') + 1)..];

    /// <summary>Roles predefinidos que lo incluyen (constantes de <see cref="Authorization.DefaultRoles"/>).</summary>
    public IReadOnlyList<string> DefaultRoles { get; init; } = [];

    /// <summary>
    /// Administra el tenant mismo (usuarios, roles, seguridad), no datos de una empresa o sucursal: un rol asignado con
    /// alcance no lo concede, y de los roles predefinidos solo lo tiene el de administrador.
    /// </summary>
    public bool AdministersTenant { get; init; }

    /// <summary>Por qué el contrato del tenant no permite usar este permiso; <c>null</c> si lo permite.</summary>
    public Error? MissingEntitlement(TenantEntitlements entitlements)
    {
        ArgumentNullException.ThrowIfNull(entitlements);
        if (!entitlements.HasModule(Module))
        {
            return LicensingErrors.ModuleNotLicensed;
        }

        return PlanFeature == Module || entitlements.HasFeature(PlanFeature) ? null : AccessErrors.PlanFeatureDisabled;
    }

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
