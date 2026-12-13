using Erp.Modules.Platform.Domain.Menu;

namespace Erp.Modules.Platform.Application.Menu;

internal interface IMenuItemReader
{
    /// <summary>Ítems vigentes que esta versión del sistema conoce.</summary>
    Task<IReadOnlyList<MenuItem>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>Cambios del administrador del tenant actual.</summary>
internal interface IMenuOverrideRepository
{
    Task<IReadOnlyList<MenuOverride>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Para modificarlos, dentro de <see cref="ExecuteInTransactionAsync{T}"/>: espera a que acabe otra edición del tenant.
    /// </summary>
    Task<IReadOnlyList<MenuOverride>> ListForUpdateAsync(CancellationToken cancellationToken);

    void Add(MenuOverride change);

    void Remove(MenuOverride change);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Favoritos y recientes de un usuario del tenant actual.</summary>
internal interface IMenuShortcutStore
{
    Task<MenuShortcuts> GetAsync(Guid userId, CancellationToken cancellationToken);

    Task AddFavoriteAsync(Guid userId, string itemCode, CancellationToken cancellationToken);

    Task RemoveFavoriteAsync(Guid userId, string itemCode, CancellationToken cancellationToken);

    /// <summary>Anota la apertura y conserva solo las últimas <paramref name="keep"/>.</summary>
    Task AddRecentAsync(Guid userId, string itemCode, int keep, CancellationToken cancellationToken);
}

/// <param name="Favorites">En el orden en que los marcó.</param>
/// <param name="Recents">El último abierto, primero.</param>
internal sealed record MenuShortcuts(IReadOnlyList<string> Favorites, IReadOnlyList<string> Recents);
