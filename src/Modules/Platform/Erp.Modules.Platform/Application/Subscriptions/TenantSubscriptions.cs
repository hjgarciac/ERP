using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Licensing;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Application.Subscriptions;

/// <summary>Contrato del tenant y los derechos que le da ahora mismo.</summary>
internal sealed record TenantSubscriptionDetails(Tenant Tenant, TenantContract Contract, TenantEntitlements Entitlements, PlanCatalog Catalog)
{
    public string? PlanCode => Catalog.Plans.FirstOrDefault(p => p.Id == Tenant.PlanId)?.Code;
}

/// <summary>Cambios del operador de plataforma en lo que un tenant tiene contratado. Rigen al instante.</summary>
internal sealed class TenantSubscriptions(
    ITenantContracts contracts,
    IPlanCatalogReader plans,
    IEntitlementsCache cache,
    ISecurityLog securityLog,
    ICurrentUser current,
    TimeProvider clock)
{
    public const string ChangedEventCode = "platform.subscription_changed";

    public async Task<Result<TenantSubscriptionDetails>> GetAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var catalog = await plans.GetAsync(cancellationToken);
        return await contracts.ExecuteAsync(
            tenantId,
            async (session, ct) =>
            {
                if (await session.FindTenantAsync(ct) is not { } tenant)
                {
                    return Result.Failure<TenantSubscriptionDetails>(SubscriptionErrors.TenantNotFound);
                }

                var contract = await session.GetContractAsync(ct);
                return Result.Success(new TenantSubscriptionDetails(
                    tenant, contract, EntitlementCalculator.Calculate(catalog, contract, clock.GetUtcNow()).Entitlements, catalog));
            },
            cancellationToken);
    }

    public async Task<Result> ChangePlanAsync(Guid tenantId, string? planCode, CancellationToken cancellationToken)
    {
        if ((await plans.GetAsync(cancellationToken)).Plans.FirstOrDefault(p => p.Code == planCode) is not { } plan)
        {
            return Result.Failure(SubscriptionErrors.PlanNotFound);
        }

        return await ChangeAsync(
            tenantId,
            "plan:" + plan.Code,
            async (session, tenant, ct) =>
            {
                var now = clock.GetUtcNow();
                var active = (await session.GetContractAsync(ct)).Subscriptions.FirstOrDefault(s => s.IsActive(now));
                if (active?.PlanId == plan.Id)
                {
                    return Result.Success();
                }

                // Se cierra antes de abrir: solo puede haber un periodo abierto. Con dos operadores a la vez, el segundo
                // falla por la versión del tenant o del periodo (409).
                tenant.ChangePlan(plan.Id);
                active?.End(now);
                await session.SaveChangesAsync(ct);
                session.Add(Subscription.Start(plan.Id, now));
                return Result.Success();
            },
            cancellationToken);
    }

    public async Task<Result> AddAddOnAsync(
        Guid tenantId, string? code, int quantity, DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken)
    {
        if ((await plans.GetAsync(cancellationToken)).AddOns.FirstOrDefault(a => a.Code == code) is not { } addOn)
        {
            return Result.Failure(SubscriptionErrors.AddOnNotFound);
        }

        var created = TenantAddOn.Create(addOn.Code, quantity, from, to, clock.GetUtcNow());
        return created.IsFailure ? Result.Failure(created.Error) : await AddAsync(tenantId, "add_on:" + code, created.Value, cancellationToken);
    }

    public async Task<Result> AddExceptionAsync(
        Guid tenantId, string? moduleCode, string? featureCode, string? reason, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var created = EntitlementGrant.Create(moduleCode, featureCode, reason, from, to, clock.GetUtcNow());
        if (created.IsFailure)
        {
            return Result.Failure(created.Error);
        }

        var catalog = await plans.GetAsync(cancellationToken);
        if (!catalog.Modules.Any(m => m.Code == moduleCode) && !catalog.Features.Any(f => f.Code == featureCode))
        {
            return Result.Failure(SubscriptionErrors.ProductNotFound);
        }

        return await AddAsync(tenantId, "exception:" + (moduleCode ?? featureCode), created.Value, cancellationToken);
    }

    /// <summary>Termina ahora un complemento o una excepción.</summary>
    public Task<Result> EndAsync<TItem>(Guid tenantId, Guid itemId, CancellationToken cancellationToken)
        where TItem : Entitled =>
        ChangeAsync(
            tenantId,
            "end:" + itemId,
            async (session, _, ct) =>
            {
                var contract = await session.GetContractAsync(ct);
                return contract.AddOns.AsEnumerable<Entitled>().Concat(contract.Exceptions).OfType<TItem>()
                    .FirstOrDefault(i => i.Id == itemId) is { } item
                    ? item.End(clock.GetUtcNow())
                    : Result.Failure(SubscriptionErrors.ItemNotFound);
            },
            cancellationToken);

    private Task<Result> AddAsync(Guid tenantId, string change, Entitled item, CancellationToken cancellationToken) =>
        ChangeAsync(
            tenantId,
            change,
            (session, _, _) =>
            {
                session.Add(item);
                return Task.FromResult(Result.Success());
            },
            cancellationToken);

    private async Task<Result> ChangeAsync(
        Guid tenantId, string change, Func<ITenantContractSession, Tenant, CancellationToken, Task<Result>> apply, CancellationToken cancellationToken)
    {
        var result = await contracts.ExecuteAsync(
            tenantId,
            async (session, ct) =>
            {
                if (await session.FindTenantAsync(ct) is not { } tenant)
                {
                    return Result.Failure(SubscriptionErrors.TenantNotFound);
                }

                var applied = await apply(session, tenant, ct);
                if (applied.IsSuccess)
                {
                    await session.SaveChangesAsync(ct);
                }

                return applied;
            },
            cancellationToken);
        if (result.IsFailure)
        {
            return result;
        }

        await cache.InvalidateAsync(tenantId);
        await securityLog.WriteAsync(new SecurityEvent(
            ChangedEventCode,
            SecurityOutcome.Succeeded,
            current.UserId,
            new Dictionary<string, string?> { ["tenantId"] = tenantId.ToString(), ["change"] = change }));
        return result;
    }
}
