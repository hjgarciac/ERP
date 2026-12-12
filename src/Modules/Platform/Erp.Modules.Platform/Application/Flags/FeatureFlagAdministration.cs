using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Identity;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Domain.Flags;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Flags;

internal interface IFlagRolloutRepository
{
    Task<IReadOnlyList<FlagRollout>> ListAsync(CancellationToken cancellationToken);

    void Add(FlagRollout rollout);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>Descarta en todos los procesos lo leído de los flags.</summary>
internal interface IFeatureFlagCache
{
    Task InvalidateRolloutsAsync();

    Task InvalidateTenantAsync(Guid tenantId);
}

internal sealed record FlagRolloutItem(FeatureFlagDefinition Flag, int Percentage);

/// <param name="Flag">Flag.</param>
/// <param name="Percentage">Porcentaje general.</param>
/// <param name="Decision">Decisión para el tenant; <c>null</c> = sigue el porcentaje.</param>
/// <param name="Enabled">Cómo lo ve el tenant.</param>
internal sealed record TenantFlagItem(FeatureFlagDefinition Flag, int Percentage, bool? Decision, bool Enabled);

/// <summary>Despliegue gradual de funciones, a cargo del operador de plataforma.</summary>
internal sealed class FeatureFlagAdministration(
    FeatureFlagCatalog catalog,
    IFlagRolloutRepository rollouts,
    ITenantContracts tenants,
    IFeatureFlagCache cache,
    ISecurityLog securityLog,
    ICurrentUser current)
{
    public const string ChangedEventCode = "platform.feature_flag_changed";

    public async Task<IReadOnlyList<FlagRolloutItem>> ListAsync(CancellationToken cancellationToken)
    {
        var saved = (await rollouts.ListAsync(cancellationToken)).ToDictionary(r => r.Flag, r => r.Percentage, StringComparer.Ordinal);
        return [.. catalog.All.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => new FlagRolloutItem(f, saved.GetValueOrDefault(f.Name)))];
    }

    public async Task<Result> SetPercentageAsync(string flag, int percentage, CancellationToken cancellationToken)
    {
        if (!catalog.Contains(flag))
        {
            return Result.Failure(FlagErrors.NotFound);
        }

        var rollout = (await rollouts.ListAsync(cancellationToken)).FirstOrDefault(r => r.Flag == flag);
        if (rollout is null)
        {
            rollout = new FlagRollout(flag);
            rollouts.Add(rollout);
        }

        var result = rollout.SetPercentage(percentage);
        if (result.IsFailure)
        {
            return result;
        }

        await rollouts.SaveChangesAsync(cancellationToken);
        await cache.InvalidateRolloutsAsync();
        await LogAsync(flag, null, $"{percentage}%");
        return result;
    }

    public async Task<Result<IReadOnlyList<TenantFlagItem>>> ListForTenantAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var all = await ListAsync(cancellationToken);
        return await tenants.ExecuteAsync(
            tenantId,
            async (session, ct) =>
            {
                if (await session.FindTenantAsync(ct) is null)
                {
                    return Result.Failure<IReadOnlyList<TenantFlagItem>>(SubscriptionErrors.TenantNotFound);
                }

                var decisions = (await session.ListFlagsAsync(ct)).ToDictionary(f => f.Flag, f => (bool?)f.Enabled, StringComparer.Ordinal);
                return Result.Success<IReadOnlyList<TenantFlagItem>>([.. all.Select(f =>
                {
                    var decision = decisions.GetValueOrDefault(f.Flag.Name);
                    return new TenantFlagItem(
                        f.Flag, f.Percentage, decision, FlagRollout.IsEnabled(f.Flag.Name, tenantId, f.Percentage, decision));
                })]);
            },
            cancellationToken);
    }

    /// <summary>Enciende, apaga o deja según el porcentaje un flag para un tenant.</summary>
    /// <param name="tenantId">Tenant.</param>
    /// <param name="flag">Nombre del flag.</param>
    /// <param name="enabled"><c>null</c> = quitar la decisión y seguir el porcentaje.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result> SetForTenantAsync(Guid tenantId, string flag, bool? enabled, CancellationToken cancellationToken)
    {
        if (!catalog.Contains(flag))
        {
            return Result.Failure(FlagErrors.NotFound);
        }

        var result = await tenants.ExecuteAsync(
            tenantId,
            async (session, ct) =>
            {
                if (await session.FindTenantAsync(ct) is null)
                {
                    return Result.Failure(SubscriptionErrors.TenantNotFound);
                }

                var decision = (await session.ListFlagsAsync(ct)).FirstOrDefault(f => f.Flag == flag);
                if (enabled is { } value)
                {
                    if (decision is null)
                    {
                        session.Add(new TenantFeatureFlag(flag, value));
                    }
                    else
                    {
                        decision.Set(value);
                    }
                }
                else if (decision is not null)
                {
                    session.Remove(decision);
                }

                await session.SaveChangesAsync(ct);
                return Result.Success();
            },
            cancellationToken);
        if (result.IsSuccess)
        {
            await cache.InvalidateTenantAsync(tenantId);
            await LogAsync(flag, tenantId, enabled switch { true => "on", false => "off", null => "rollout" });
        }

        return result;
    }

    private Task LogAsync(string flag, Guid? tenantId, string value) => securityLog.WriteAsync(new SecurityEvent(
        ChangedEventCode,
        SecurityOutcome.Succeeded,
        current.UserId,
        new Dictionary<string, string?> { ["flag"] = flag, ["tenantId"] = tenantId?.ToString(), ["value"] = value }));
}
