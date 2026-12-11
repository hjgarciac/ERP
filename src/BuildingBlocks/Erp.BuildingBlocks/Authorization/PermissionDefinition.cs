using System.Text.RegularExpressions;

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

    /// <summary>Funcionalidad del plan que habilita el permiso (derecho del plan del tenant).</summary>
    public string PlanFeature { get; }

    /// <summary>Módulo dueño: primer segmento del nombre.</summary>
    public string Module => Name[..Name.IndexOf('.', StringComparison.Ordinal)];

    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
