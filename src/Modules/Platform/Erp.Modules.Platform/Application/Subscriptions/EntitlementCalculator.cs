using Erp.BuildingBlocks.Licensing;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;

namespace Erp.Modules.Platform.Application.Subscriptions;

/// <summary>Lo que el tenant ha tenido contratado, vigente o no.</summary>
internal sealed record TenantContract(
    IReadOnlyList<Subscription> Subscriptions, IReadOnlyList<TenantAddOn> AddOns, IReadOnlyList<EntitlementGrant> Exceptions);

/// <param name="Entitlements">Derechos en ese instante.</param>
/// <param name="NextChange">Cuándo empieza o termina algo y hay que volver a calcular.</param>
internal sealed record CalculatedEntitlements(TenantEntitlements Entitlements, DateTimeOffset? NextChange);

/// <summary>Derechos = módulos básicos + plan + complementos + excepciones, todo lo vigente en un instante.</summary>
internal static class EntitlementCalculator
{
    public static CalculatedEntitlements Calculate(PlanCatalog catalog, TenantContract contract, DateTimeOffset now)
    {
        var modules = catalog.Modules.Where(m => m.IsCore).Select(m => m.Code).ToHashSet(StringComparer.Ordinal);
        var features = new HashSet<string>(StringComparer.Ordinal);
        var included = IncludedLimits.Nothing;

        if (contract.Subscriptions.FirstOrDefault(s => s.IsActive(now)) is { } subscription)
        {
            var plan = catalog.Plans.Single(p => p.Id == subscription.PlanId);
            modules.UnionWith(plan.Modules.Select(m => m.ModuleCode));
            features.UnionWith(plan.Features.Select(f => f.FeatureCode));
            included = new IncludedLimits(
                plan.MaxCompanies, plan.MaxBranches, plan.IncludedFiscalDocuments, plan.IncludedUsers, plan.IncludedStorageBytes);
        }

        foreach (var item in contract.AddOns.Where(a => a.IsActive(now)))
        {
            var addOn = catalog.AddOns.Single(a => a.Code == item.AddOnCode);
            if (addOn.ModuleCode is { } module)
            {
                modules.Add(module);
            }

            // Sobre un límite a medida (null) no hay nada que sumar.
            included = included with
            {
                Branches = included.Branches + (addOn.ExtraBranches * item.Quantity),
                FiscalDocuments = included.FiscalDocuments + (addOn.ExtraFiscalDocuments * item.Quantity),
                Users = included.Users + (addOn.ExtraUsers * item.Quantity),
                StorageBytes = included.StorageBytes + (addOn.ExtraStorageBytes * item.Quantity),
            };
        }

        foreach (var exception in contract.Exceptions.Where(e => e.IsActive(now)))
        {
            if (exception.ModuleCode is { } module)
            {
                modules.Add(module);
            }
            else
            {
                features.Add(exception.FeatureCode!);
            }
        }

        var next = contract.Subscriptions.AsEnumerable<Entitled>().Concat(contract.AddOns).Concat(contract.Exceptions)
            .SelectMany(e => new[] { e.ValidFrom, e.ValidTo })
            .Where(at => at > now)
            .Min();
        return new CalculatedEntitlements(new TenantEntitlements([.. modules], [.. features], included), next);
    }
}
