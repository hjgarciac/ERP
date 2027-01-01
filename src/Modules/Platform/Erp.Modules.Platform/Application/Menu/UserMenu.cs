using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Erp.Modules.Platform.Domain.Menu;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Menu;

/// <summary>Ítem del menú de un usuario, ya traducido.</summary>
internal sealed record UserMenuItem(
    string Code, string? ParentCode, string Label, string Icon, string? Route, IReadOnlyList<string> Keywords);

/// <summary>
/// Menú del usuario que pregunta: lo contratado, sus permisos y los flags, con los cambios del administrador. Se guarda por
/// usuario e idioma; cambiar sus roles, el plan, un flag o el propio menú lo descarta al instante en todos los procesos.
/// </summary>
internal sealed class UserMenu(
    IMenuItemReader items,
    IMenuOverrideRepository overrides,
    IEnumerable<IMenuCondition> conditions,
    IMenuShortcutStore shortcuts,
    IEntitlements entitlements,
    IFeatureFlags flags,
    IPermissionResolver permissions,
    PermissionCatalog permissionCatalog,
    TranslationCatalog translations,
    ITenantCache cache,
    ITenantContext tenant,
    ICurrentUser current,
    IUserContext context)
{
    public const int RecentLimit = 8;

    /// <summary>
    /// Lo máximo que viviría un menú viejo por algo que no avisa al cambiar: un derecho que vence por fecha o un despliegue.
    /// Mostrar un ítem de más no concede nada: la Api comprueba cada petición.
    /// </summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    private TenantUser User => context.User ?? throw new InvalidOperationException("No hay un usuario del tenant en el contexto.");

    /// <summary>Cada padre seguido de sus hijos, en orden.</summary>
    /// <param name="requestedLanguages">Idiomas que pide el cliente; si no hay ninguno disponible, el del perfil.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<IReadOnlyList<UserMenuItem>> GetAsync(IEnumerable<string?> requestedLanguages, CancellationToken cancellationToken)
    {
        var tenantId = TenantId;
        var language = translations.Resolve(requestedLanguages.Append(User.Language));
        return await cache.GetOrLoadAsync(
            tenantId,
            CacheAreas.Menu,
            $"{current.UserId:N}:{language}",
            Lifetime,
            () => CalculateAsync(tenantId, language, cancellationToken),
            new CacheDependency(tenantId, CacheAreas.Access),
            new CacheDependency(tenantId, CacheAreas.Entitlements),
            new CacheDependency(tenantId, CacheAreas.Flags),
            new CacheDependency(CacheAreas.Everyone, CacheAreas.Flags));
    }

    /// <summary>Favoritos y recientes que siguen en su menú.</summary>
    public async Task<MenuShortcuts> GetShortcutsAsync(CancellationToken cancellationToken)
    {
        var pages = await GetPagesAsync(cancellationToken);
        var saved = await shortcuts.GetAsync(User.Id, cancellationToken);
        return new MenuShortcuts([.. saved.Favorites.Where(pages.Contains)], [.. saved.Recents.Where(pages.Contains)]);
    }

    public async Task<Result> AddFavoriteAsync(string itemCode, CancellationToken cancellationToken)
    {
        if (!(await GetPagesAsync(cancellationToken)).Contains(itemCode))
        {
            return Result.Failure(MenuErrors.ItemNotFound);
        }

        await shortcuts.AddFavoriteAsync(User.Id, itemCode, cancellationToken);
        return Result.Success();
    }

    /// <summary>Vale también para uno que ya no está en su menú, o que no era favorito.</summary>
    public Task RemoveFavoriteAsync(string itemCode, CancellationToken cancellationToken) =>
        shortcuts.RemoveFavoriteAsync(User.Id, itemCode, cancellationToken);

    public async Task<Result> RecordOpenedAsync(string itemCode, CancellationToken cancellationToken)
    {
        if (!(await GetPagesAsync(cancellationToken)).Contains(itemCode))
        {
            return Result.Failure(MenuErrors.ItemNotFound);
        }

        await shortcuts.AddRecentAsync(User.Id, itemCode, RecentLimit, cancellationToken);
        return Result.Success();
    }

    /// <summary>Ítems que abren una pantalla; los grupos no se marcan.</summary>
    private async Task<HashSet<string>> GetPagesAsync(CancellationToken cancellationToken) =>
        (await GetAsync([], cancellationToken)).Where(i => i.Route is not null).Select(i => i.Code).ToHashSet(StringComparer.Ordinal);

    private async Task<List<UserMenuItem>> CalculateAsync(Guid tenantId, string language, CancellationToken cancellationToken)
    {
        var licensed = await entitlements.GetAsync(tenantId, cancellationToken);
        var access = new MenuAccess(
            licensed,
            await permissions.GetUsableAsync(permissionCatalog, licensed, tenantId, current.UserId, cancellationToken),
            await flags.GetEnabledAsync(tenantId, cancellationToken));
        var hidden = await conditions.HiddenItemsAsync(cancellationToken);
        var nodes = MenuTree.ForUser(
            [.. (await items.ListAsync(cancellationToken)).Where(i => !hidden.Contains(i.Code))], await overrides.ListAsync(cancellationToken), access);
        return [.. nodes.Select(n => new UserMenuItem(
            n.Item.Code,
            n.Item.ParentCode,
            n.Override?.Label ?? translations.LabelOf(n.Item, language),
            n.Item.Icon,
            n.Item.Route,
            translations.KeywordsOf(n.Item, language)))];
    }
}

internal static class MenuTranslations
{
    public static string LabelOf(this TranslationCatalog translations, MenuItem item, string language) =>
        translations.Find(language, item.LabelKey) ?? item.Code;

    public static IReadOnlyList<string> KeywordsOf(this TranslationCatalog translations, MenuItem item, string language) =>
        translations.Find(language, item.LabelKey + ".keywords")
            ?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}
