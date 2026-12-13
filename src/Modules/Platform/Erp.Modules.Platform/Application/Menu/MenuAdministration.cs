using Erp.BuildingBlocks.Caching;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Erp.Modules.Platform.Contracts.Menu;
using Erp.Modules.Platform.Domain.Menu;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Menu;

/// <param name="Version">Para guardar: si otro administrador cambió el menú entretanto, ya no valdrá.</param>
/// <param name="Items">Cada padre seguido de sus hijos, en el orden actual.</param>
internal sealed record MenuSettings(string Version, IReadOnlyList<MenuSetting> Items);

/// <param name="Item">Declaración.</param>
/// <param name="DefaultLabel">Nombre traducido.</param>
/// <param name="Label">Nombre propio del tenant.</param>
/// <param name="Hidden">Oculto para todo el tenant.</param>
/// <param name="DefaultPosition">Su posición entre sus hermanos si nadie los hubiera reordenado.</param>
internal sealed record MenuSetting(MenuItem Item, string DefaultLabel, string? Label, bool Hidden, int DefaultPosition);

internal sealed record MenuChange(string Code, bool Hidden, string? Label);

/// <summary>El administrador del tenant reordena, oculta y renombra los ítems para todos sus usuarios.</summary>
internal sealed class MenuAdministration(
    IMenuItemReader items,
    IMenuOverrideRepository overrides,
    IEntitlements entitlements,
    IFeatureFlags flags,
    TranslationCatalog translations,
    IIntegrationEventPublisher events,
    ITenantCache cache,
    ITenantContext tenant,
    IUserContext context)
{
    private Guid TenantId => tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");

    public async Task<MenuSettings> GetAsync(IEnumerable<string?> requestedLanguages, CancellationToken cancellationToken)
    {
        var language = translations.Resolve(requestedLanguages.Append(context.User?.Language));
        var changes = await overrides.ListAsync(cancellationToken);
        var nodes = await ListAvailableAsync(changes, cancellationToken);
        var positions = nodes.GroupBy(n => n.Item.ParentCode)
            .SelectMany(siblings => MenuTree.InDeclaredOrder(siblings.Select(n => n.Item)).Select((item, position) => (item.Code, position)))
            .ToDictionary(p => p.Code, p => p.position, StringComparer.Ordinal);
        return new MenuSettings(
            MenuTree.VersionOf(changes),
            [.. nodes.Select(n => new MenuSetting(
                n.Item,
                translations.LabelOf(n.Item, language),
                n.Override?.Label,
                n.Override is { IsHidden: true },
                positions[n.Item.Code]))]);
    }

    /// <summary>
    /// Guarda el menú completo. Los ítems que no se envían (p. ej. de un módulo que ya no está en el plan) no se tocan.
    /// </summary>
    /// <param name="version">La que vio quien edita.</param>
    /// <param name="changes">El orden entre hermanos es el de la lista.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result> SaveAsync(string version, IReadOnlyList<MenuChange> changes, CancellationToken cancellationToken)
    {
        var available = (await ListAvailableAsync([], cancellationToken)).ToDictionary(n => n.Item.Code, n => n.Item, StringComparer.Ordinal);
        var valid = new List<(MenuItem Item, bool Hidden, string? Label)>();
        foreach (var change in changes)
        {
            // Se saca de los disponibles: uno repetido tampoco se encuentra.
            if (!available.Remove(change.Code, out var item))
            {
                return Result.Failure(MenuErrors.ItemUnknown.With("item", change.Code));
            }

            if (change.Hidden && !item.CanHide)
            {
                return Result.Failure(MenuErrors.ItemRequired.With("item", change.Code));
            }

            var label = MenuOverride.NormalizeLabel(change.Label);
            if (label.IsFailure)
            {
                return Result.Failure(label.Error.With("item", change.Code));
            }

            valid.Add((item, change.Hidden, label.Value));
        }

        var saved = await overrides.ExecuteInTransactionAsync(
            async ct =>
            {
                var current = await overrides.ListForUpdateAsync(ct);
                if (MenuTree.VersionOf(current) != version)
                {
                    return Result.Failure<bool>(CommonErrors.ConcurrencyConflict);
                }

                if (!Apply(current.ToDictionary(o => o.ItemCode, StringComparer.Ordinal), valid))
                {
                    return Result.Success(false);
                }

                events.Publish(new MenuChanged());
                await overrides.SaveChangesAsync(ct);
                return Result.Success(true);
            },
            cancellationToken);
        if (saved.IsFailure)
        {
            return Result.Failure(saved.Error);
        }

        if (saved.Value)
        {
            await cache.TryInvalidateAsync(TenantId, CacheAreas.Menu);
        }

        return Result.Success();
    }

    private bool Apply(Dictionary<string, MenuOverride> current, List<(MenuItem Item, bool Hidden, string? Label)> changes)
    {
        var changed = false;
        foreach (var siblings in changes.GroupBy(c => c.Item.ParentCode))
        {
            var ordered = siblings.Select(s => s.Item).ToList();

            // En el orden declarado no se guarda posición: los ítems que se añadan en el futuro caerán en su sitio.
            var reordered = !ordered.SequenceEqual(MenuTree.InDeclaredOrder(ordered));
            foreach (var (index, (item, hidden, label)) in siblings.Index())
            {
                int? position = reordered ? index : null;
                var existing = current.GetValueOrDefault(item.Code);
                if (position is null && !hidden && label is null)
                {
                    if (existing is not null)
                    {
                        overrides.Remove(existing);
                        changed = true;
                    }
                }
                else if (existing is null)
                {
                    overrides.Add(MenuOverride.For(item.Code, position, hidden, label));
                    changed = true;
                }
                else
                {
                    changed |= existing.Change(position, hidden, label);
                }
            }
        }

        return changed;
    }

    private async Task<IReadOnlyList<MenuNode>> ListAvailableAsync(
        IReadOnlyCollection<MenuOverride> changes, CancellationToken cancellationToken) =>
        MenuTree.ForAdministration(
            await items.ListAsync(cancellationToken),
            changes,
            await entitlements.GetAsync(TenantId, cancellationToken),
            await flags.GetEnabledAsync(TenantId, cancellationToken));
}
