using System.Reflection;
using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Translations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Menu;

/// <summary>
/// Ítem de menú que declara un módulo. Es el dato semilla de <c>platform.menu_item</c>: lo copia allí tools/Erp.Migrator.
/// Su texto es la traducción <see cref="LabelKey"/> y, para buscarlo, <see cref="KeywordsKey"/>.
/// </summary>
public sealed partial record MenuItemDefinition
{
    public const int CodeMaxLength = 100;

    /// <summary>Ítem con lo obligatorio; lo demás se indica al crearlo.</summary>
    /// <param name="code"><c>modulo.nombre</c> en minúsculas; estable: lo guardan las preferencias de cada tenant y usuario.</param>
    /// <param name="order">Posición entre los ítems con el mismo padre.</param>
    /// <param name="icon">Nombre del icono (catálogo del frontend).</param>
    public MenuItemDefinition(string code, int order, string icon)
    {
        if (code is null || !CodePattern().IsMatch(code))
        {
            throw new ArgumentException($"Ítem de menú '{code}' inválido: debe ser modulo.nombre en minúsculas (a-z, 0-9, _).", nameof(code));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(icon);
        Code = code;
        Order = order;
        Icon = icon;
    }

    public string Code { get; }

    public int Order { get; }

    public string Icon { get; }

    /// <summary>Código del ítem que lo contiene, quizá de otro módulo; <c>null</c> = primer nivel.</summary>
    public string? Parent { get; init; }

    /// <summary>Ruta del frontend; <c>null</c> = solo agrupa.</summary>
    public string? Route { get; init; }

    /// <summary>Permiso que exige la pantalla; <c>null</c> = cualquier usuario.</summary>
    public string? Permission { get; init; }

    /// <summary>Funcionalidad fina del plan, además del módulo.</summary>
    public string? Feature { get; init; }

    /// <summary>Flag que debe estar encendido.</summary>
    public FeatureFlagDefinition? Flag { get; init; }

    /// <summary>En falso, el administrador no puede ocultarlo: sin él no podría deshacer sus cambios.</summary>
    public bool CanHide { get; init; } = true;

    public string Module => Code[..Code.IndexOf('.', StringComparison.Ordinal)];

    public string LabelKey => "menu." + Code;

    public string KeywordsKey => LabelKey + ".keywords";

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}\\.[a-z][a-z0-9_]{0,58}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

/// <summary>
/// Condición de unos ítems de menú que no depende del plan, los permisos ni los flags: p. ej. que alguna empresa del tenant use lo que
/// muestran. La pone el módulo dueño de los ítems con <see cref="MenuExtensions.AddMenuCondition{T}"/>.
/// </summary>
public interface IMenuCondition
{
    /// <summary>Ítems que solo se muestran si se cumple.</summary>
    IReadOnlyCollection<string> Items { get; }

    Task<bool> IsMetAsync(CancellationToken cancellationToken);
}

/// <summary>Secciones de primer nivel comunes. Las declara la plataforma; cualquier módulo puede colgar ítems de ellas.</summary>
public static class MenuSections
{
    public const string General = "platform.general";
    public const string Administration = "platform.administration";
    public const string Account = "platform.account";
}

/// <summary>Todos los ítems declarados por los módulos, comprobados entre sí.</summary>
public sealed class MenuItemCatalog
{
    private readonly Dictionary<string, MenuItemDefinition> _byCode;

    public MenuItemCatalog(
        IEnumerable<MenuItemDefinition> definitions, PermissionCatalog permissions, FeatureFlagCatalog flags, TranslationCatalog translations)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(translations);
        _byCode = new Dictionary<string, MenuItemDefinition>(StringComparer.Ordinal);
        foreach (var item in definitions)
        {
            if (!_byCode.TryAdd(item.Code, item))
            {
                throw new InvalidOperationException($"El ítem de menú '{item.Code}' está declarado más de una vez.");
            }
        }

        foreach (var item in _byCode.Values)
        {
            CheckParents(item);
            if (item.Permission is { } permission && !permissions.TryGet(permission, out _))
            {
                throw Invalid(item, $"ningún módulo declara el permiso '{permission}'");
            }

            if (item.Flag is { } flag && !flags.Contains(flag.Name))
            {
                throw Invalid(item, $"ningún módulo declara el flag '{flag.Name}'");
            }

            if (translations.Find(TranslationCatalog.DefaultLanguage, item.LabelKey) is null)
            {
                throw Invalid(item, $"falta la traducción '{item.LabelKey}'");
            }
        }
    }

    public IReadOnlyCollection<MenuItemDefinition> All => _byCode.Values;

    public bool Contains(string code) => _byCode.ContainsKey(code);

    private void CheckParents(MenuItemDefinition item)
    {
        var ancestors = new HashSet<string>(StringComparer.Ordinal) { item.Code };
        for (var current = item; current.Parent is { } code;)
        {
            if (!_byCode.TryGetValue(code, out var parent))
            {
                throw Invalid(item, $"su padre '{code}' no existe");
            }

            if (!ancestors.Add(code))
            {
                throw Invalid(item, "está dentro de sí mismo");
            }

            if (!item.CanHide && parent.CanHide)
            {
                throw Invalid(item, $"no se puede ocultar, pero su padre '{code}' sí");
            }

            current = parent;
        }
    }

    private static InvalidOperationException Invalid(MenuItemDefinition item, string reason) =>
        new($"Ítem de menú '{item.Code}': {reason}.");
}

public static class MenuExtensions
{
    public static IServiceCollection AddMenuCondition<T>(this IServiceCollection services)
        where T : class, IMenuCondition
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IMenuCondition, T>();
    }

    /// <summary>Ítems que no se muestran porque su condición no se cumple.</summary>
    public static async Task<IReadOnlyCollection<string>> HiddenItemsAsync(
        this IEnumerable<IMenuCondition> conditions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var condition in conditions)
        {
            if (!await condition.IsMetAsync(cancellationToken))
            {
                hidden.UnionWith(condition.Items);
            }
        }

        return hidden;
    }

    /// <summary>Declara los ítems de un módulo, cuyos textos trae su ensamblado (<see cref="TranslationExtensions.AddTranslations"/>).</summary>
    public static IServiceCollection AddMenuItems(
        this IServiceCollection services, string moduleName, Assembly translations, params MenuItemDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el ítem de menú '{definition.Code}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        services.AddTranslations(translations);
        services.TryAddSingleton<MenuItemCatalog>();
        return services.AddErpFeatureFlags();
    }
}
