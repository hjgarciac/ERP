using Dapper;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Platform.Application.Menu;
using Erp.Modules.Platform.Contracts.Menu;
using Erp.Modules.Platform.Domain.Menu;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Modules.Platform.Infrastructure;

internal sealed class MenuItemReader(PlatformDbContext db, MenuItemCatalog catalog) : IMenuItemReader
{
    // Durante un despliegue la tabla ya puede tener ítems de pantallas que esta versión aún no tiene.
    public async Task<IReadOnlyList<MenuItem>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.ExecuteInTenantTransactionAsync(
                ct => db.MenuItems.AsNoTracking().Where(i => i.RetiredAt == null).ToListAsync(ct), cancellationToken))
            .Where(i => catalog.Contains(i.Code))];
}

internal sealed class MenuOverrideRepository(PlatformTenantDbContext db, ITenantContext tenant) : IMenuOverrideRepository
{
    public Task<IReadOnlyList<MenuOverride>> ListAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<MenuOverride>>(
            async ct => await db.MenuOverrides.AsNoTracking().ToListAsync(ct), cancellationToken);

    public async Task<IReadOnlyList<MenuOverride>> ListForUpdateAsync(CancellationToken cancellationToken)
    {
        var name = $"platform.menu:{tenant.TenantId}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", cancellationToken);
        return await db.MenuOverrides.ToListAsync(cancellationToken);
    }

    public void Add(MenuOverride change) => db.MenuOverrides.Add(change);

    public void Remove(MenuOverride change) => db.MenuOverrides.Remove(change);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => PlatformSave.SaveAsync(db, cancellationToken);

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(work, cancellationToken);
}

/// <summary>Sentencias atómicas: el mismo usuario puede tener varias pestañas abiertas.</summary>
internal sealed class MenuShortcutStore(PlatformTenantDbContext db, ITenantContext tenant, ICurrentUser current, TimeProvider clock)
    : IMenuShortcutStore
{
    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    public Task<MenuShortcuts> GetAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct => new MenuShortcuts(
                await db.MenuFavorites.AsNoTracking().Where(f => f.UserId == userId)
                    .OrderBy(f => f.AddedAt).ThenBy(f => f.ItemCode).Select(f => f.ItemCode).ToListAsync(ct),
                await db.MenuRecents.AsNoTracking().Where(r => r.UserId == userId)
                    .OrderByDescending(r => r.OpenedAt).ThenBy(r => r.ItemCode).Select(r => r.ItemCode).ToListAsync(ct)),
            cancellationToken);

    public Task AddFavoriteAsync(Guid userId, string itemCode, CancellationToken cancellationToken)
    {
        var (tenantId, now, user) = (TenantId, clock.GetUtcNow(), current.UserId);
        return db.ExecuteInTenantTransactionAsync(
            ct => db.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO platform.menu_favorite (tenant_id, user_id, item_code, added_at, created_at, created_by)
                 VALUES ({tenantId}, {userId}, {itemCode}, {now}, {now}, {user})
                 ON CONFLICT DO NOTHING
                 """, ct),
            cancellationToken);
    }

    public Task RemoveFavoriteAsync(Guid userId, string itemCode, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.MenuFavorites.Where(f => f.UserId == userId && f.ItemCode == itemCode).ExecuteDeleteAsync(ct), cancellationToken);

    public Task AddRecentAsync(Guid userId, string itemCode, int keep, CancellationToken cancellationToken)
    {
        var (tenantId, now, user) = (TenantId, clock.GetUtcNow(), current.UserId);
        return db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                // De una en una por usuario: cada apertura escribe su fila y borra otras, y dos a la vez se bloquearían entre sí.
                var name = $"platform.menu_recent:{tenantId}:{userId}";
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct);
                await db.Database.ExecuteSqlAsync(
                    $"""
                     INSERT INTO platform.menu_recent AS r (tenant_id, user_id, item_code, opened_at, created_at, created_by)
                     VALUES ({tenantId}, {userId}, {itemCode}, {now}, {now}, {user})
                     ON CONFLICT (tenant_id, user_id, item_code) DO UPDATE
                        SET opened_at = greatest(r.opened_at, {now}), updated_at = {now}, updated_by = {user}
                     """, ct);
                return await db.Database.ExecuteSqlAsync(
                    $"""
                     DELETE FROM platform.menu_recent
                      WHERE tenant_id = {tenantId} AND user_id = {userId} AND item_code NOT IN (
                            SELECT item_code FROM platform.menu_recent
                             WHERE tenant_id = {tenantId} AND user_id = {userId}
                             ORDER BY opened_at DESC, item_code LIMIT {keep})
                     """, ct);
            },
            cancellationToken);
    }
}

internal sealed class MenuCatalogSync(MenuItemCatalog catalog, PlatformDbContext db) : IMenuCatalogSync
{
    // Una sola inserción: la jerarquía se comprueba al terminar la sentencia, así que el orden no importa.
    private const string Sql =
        """
        SELECT pg_advisory_xact_lock(hashtext('platform.menu_item'));

        INSERT INTO platform.menu_item AS i
               (code, parent_code, module, sort_order, icon, route, label_key, permission, feature, flag, can_hide,
                created_at, created_by)
        SELECT d.*, now(), @User
          FROM unnest(@Codes, @Parents, @Modules, @Orders, @Icons, @Routes, @Labels, @Permissions, @Features,
                      @Flags, @Hideable) AS d
        ON CONFLICT (code) DO UPDATE
           SET parent_code = excluded.parent_code, module = excluded.module, sort_order = excluded.sort_order,
               icon = excluded.icon, route = excluded.route, label_key = excluded.label_key,
               permission = excluded.permission, feature = excluded.feature, flag = excluded.flag,
               can_hide = excluded.can_hide, retired_at = NULL, updated_at = now(), updated_by = @User
         WHERE (i.parent_code, i.module, i.sort_order, i.icon, i.route, i.label_key, i.permission, i.feature, i.flag,
                i.can_hide, i.retired_at)
               IS DISTINCT FROM
               (excluded.parent_code, excluded.module, excluded.sort_order, excluded.icon, excluded.route,
                excluded.label_key, excluded.permission, excluded.feature, excluded.flag, excluded.can_hide,
                NULL::timestamptz);

        UPDATE platform.menu_item SET retired_at = now(), updated_at = now(), updated_by = @User
         WHERE code <> ALL (@Codes) AND retired_at IS NULL;
        """;

    public Task SynchronizeAsync(CancellationToken cancellationToken)
    {
        var items = catalog.All.OrderBy(i => i.Code, StringComparer.Ordinal).ToList();
        var parameters = new
        {
            User = SystemUser.Id,
            Codes = items.ConvertAll(i => i.Code).ToArray(),
            Parents = items.ConvertAll(i => i.Parent).ToArray(),
            Modules = items.ConvertAll(i => i.Module).ToArray(),
            Orders = items.ConvertAll(i => i.Order).ToArray(),
            Icons = items.ConvertAll(i => i.Icon).ToArray(),
            Routes = items.ConvertAll(i => i.Route).ToArray(),
            Labels = items.ConvertAll(i => i.LabelKey).ToArray(),
            Permissions = items.ConvertAll(i => i.Permission).ToArray(),
            Features = items.ConvertAll(i => i.Feature).ToArray(),
            Flags = items.ConvertAll(i => i.Flag?.Name).ToArray(),
            Hideable = items.ConvertAll(i => i.CanHide).ToArray(),
        };
        return db.ExecuteInTenantTransactionAsync(
            ct => db.Database.GetDbConnection().ExecuteAsync(new CommandDefinition(
                Sql, parameters, db.Database.CurrentTransaction!.GetDbTransaction(), cancellationToken: ct)),
            cancellationToken);
    }
}
