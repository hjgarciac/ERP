using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.Modules.Platform.Application.Menu;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Platform.Endpoints;

/// <summary>Menú de cada usuario, con sus atajos, y su organización por el administrador del tenant.</summary>
internal static class MenuEndpoints
{
    public const string MyMenuRoute = "/api/v1/me/menu";
    public const string SettingsRoute = PlatformEndpoints.RoutePrefix + "/menu";

    public static IEndpointRouteBuilder MapMenuEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var mine = endpoints.MapGroup(MyMenuRoute).WithTags("Menu")
            .AllowWithoutPermission("Cada usuario ve su propio menú, filtrado por sus permisos, y guarda sus propios atajos.");
        mine.MapGet("/", GetAsync).WithName("GetMyMenu");
        mine.MapGet("/shortcuts", GetShortcutsAsync).WithName("GetMyMenuShortcuts");
        mine.MapPut("/favorites/{code}", AddFavoriteAsync).RequireIdempotency<NoBody>().WithName("AddMyMenuFavorite");
        mine.MapDelete("/favorites/{code}", RemoveFavoriteAsync).RequireIdempotency<NoBody>().WithName("RemoveMyMenuFavorite");
        mine.MapPut("/recents/{code}", RecordOpenedAsync).RequireIdempotency<NoBody>().WithName("RecordMyMenuItemOpened");

        var settings = endpoints.MapGroup(SettingsRoute).WithTags("Menu");
        settings.MapGet("/", GetSettingsAsync).RequirePermission(PlatformPermissions.MenuManage).WithName("GetMenuSettings");
        settings.MapPut("/", SaveSettingsAsync)
            .RequirePermission(PlatformPermissions.MenuManage)
            .RequireIdempotency<SaveMenuRequest>()
            .WithName("SaveMenuSettings");
        return endpoints;
    }

    private static async Task<Ok<MenuResponse>> GetAsync(HttpRequest request, UserMenu menu, CancellationToken cancellationToken) =>
        TypedResults.Ok(new MenuResponse([.. (await menu.GetAsync(LanguagesOf(request), cancellationToken))
            .Select(i => new MenuItemResponse(i.Code, i.ParentCode, i.Label, i.Icon, i.Route, i.Keywords))]));

    private static async Task<Ok<MenuShortcutsResponse>> GetShortcutsAsync(UserMenu menu, CancellationToken cancellationToken)
    {
        var shortcuts = await menu.GetShortcutsAsync(cancellationToken);
        return TypedResults.Ok(new MenuShortcutsResponse(shortcuts.Favorites, shortcuts.Recents));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> AddFavoriteAsync(
        string code, UserMenu menu, CancellationToken cancellationToken)
    {
        var result = await menu.AddFavoriteAsync(code, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static async Task<NoContent> RemoveFavoriteAsync(string code, UserMenu menu, CancellationToken cancellationToken)
    {
        await menu.RemoveFavoriteAsync(code, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RecordOpenedAsync(
        string code, UserMenu menu, CancellationToken cancellationToken)
    {
        var result = await menu.RecordOpenedAsync(code, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<MenuSettingsResponse>> GetSettingsAsync(
        HttpRequest request, MenuAdministration menu, CancellationToken cancellationToken) =>
        TypedResults.Ok(MenuSettingsResponse.From(await menu.GetAsync(LanguagesOf(request), cancellationToken)));

    private static async Task<Results<Ok<MenuSettingsResponse>, ProblemHttpResult>> SaveSettingsAsync(
        SaveMenuRequest request, HttpRequest http, MenuAdministration menu, CancellationToken cancellationToken)
    {
        var result = await menu.SaveAsync(
            request.Version ?? string.Empty,
            [.. (request.Items ?? []).Select(i => new MenuChange(i?.Code ?? string.Empty, i?.Hidden ?? false, i?.Label))],
            cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(MenuSettingsResponse.From(await menu.GetAsync(LanguagesOf(http), cancellationToken)))
            : result.Error.ToTypedProblem();
    }

    /// <summary>Idiomas del header <c>Accept-Language</c>, por preferencia.</summary>
    private static IEnumerable<string?> LanguagesOf(HttpRequest request) =>
        request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value);
}

/// <summary>Menú del usuario.</summary>
/// <param name="Items">Solo lo que puede usar: cada padre seguido de sus hijos, ya en orden.</param>
public sealed record MenuResponse(IReadOnlyList<MenuItemResponse> Items);

/// <summary>Ítem del menú del usuario.</summary>
/// <param name="Code">Estable: identifica el ítem en favoritos y recientes.</param>
/// <param name="ParentCode">Ítem que lo contiene; <c>null</c> = primer nivel.</param>
/// <param name="Label">Nombre traducido, o el que le puso el administrador.</param>
/// <param name="Icon">Nombre del icono.</param>
/// <param name="Route">Ruta del frontend; <c>null</c> = solo agrupa.</param>
/// <param name="Keywords">Sinónimos para buscarlo.</param>
public sealed record MenuItemResponse(
    string Code, string? ParentCode, string Label, string Icon, string? Route, IReadOnlyList<string> Keywords);

/// <summary>Atajos del usuario, como códigos de ítems de su menú.</summary>
/// <param name="Favorites">En el orden en que los marcó.</param>
/// <param name="Recents">El último abierto, primero.</param>
public sealed record MenuShortcutsResponse(IReadOnlyList<string> Favorites, IReadOnlyList<string> Recents);

/// <summary>Menú del tenant tal como lo organiza el administrador.</summary>
/// <param name="Version">Se devuelve al guardar; si el menú cambió entretanto, 409.</param>
/// <param name="Items">Lo disponible en el tenant, incluido lo oculto: cada padre seguido de sus hijos.</param>
public sealed record MenuSettingsResponse(string Version, IReadOnlyList<MenuSettingResponse> Items)
{
    internal static MenuSettingsResponse From(MenuSettings settings) => new(
        settings.Version,
        [.. settings.Items.Select(s => new MenuSettingResponse(
            s.Item.Code, s.Item.ParentCode, s.Item.Icon, s.Item.Route, s.DefaultLabel, s.Label, s.Hidden, s.Item.CanHide, s.DefaultPosition))]);
}

/// <summary>Ítem que el administrador puede organizar.</summary>
/// <param name="DefaultLabel">Nombre traducido.</param>
/// <param name="Label">Nombre propio del tenant; <c>null</c> = el traducido.</param>
/// <param name="CanHide">En falso, es imprescindible para administrar el menú.</param>
/// <param name="DefaultPosition">Posición original entre sus hermanos.</param>
public sealed record MenuSettingResponse(
    string Code,
    string? ParentCode,
    string Icon,
    string? Route,
    string DefaultLabel,
    string? Label,
    bool Hidden,
    bool CanHide,
    int DefaultPosition);

/// <summary>Body de <c>PUT /platform/menu</c>.</summary>
/// <param name="Version">La que devolvió la lectura.</param>
/// <param name="Items">Todos los ítems; el orden entre los que comparten padre es el de la lista.</param>
public sealed record SaveMenuRequest(string? Version, IReadOnlyList<SaveMenuItemRequest?>? Items);

/// <summary>Cómo queda un ítem.</summary>
/// <param name="Code">Ítem.</param>
/// <param name="Hidden">Ocultarlo a todos los usuarios, con lo que contiene.</param>
/// <param name="Label">Nombre propio; <c>null</c> o vacío = el traducido.</param>
public sealed record SaveMenuItemRequest(string? Code, bool Hidden, string? Label);
