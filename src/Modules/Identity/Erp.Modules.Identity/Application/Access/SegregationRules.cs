using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.Modules.Identity.Domain.Roles;
using Erp.Modules.Identity.Domain.Security;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Identity.Application.Access;

internal sealed record SegregationSetting(ApprovableResource Resource, bool Enforced);

/// <summary>"Quien crea no aprueba" por tipo de documento, según lo configuró el tenant.</summary>
internal sealed class SegregationRules(
    ISegregationRuleRepository rules, ApprovableResourceCatalog catalog, IUserContext current, ISecurityLog securityLog)
    : ISegregationRules
{
    public async Task<bool?> FindAsync(string resourceType, CancellationToken cancellationToken) =>
        (await rules.FindAsync(resourceType, cancellationToken))?.Enforced;

    public async Task<IReadOnlyList<SegregationSetting>> ListAsync(CancellationToken cancellationToken)
    {
        var configured = (await rules.ListAsync(cancellationToken)).ToDictionary(r => r.ResourceType, r => r.Enforced, StringComparer.Ordinal);
        return [.. catalog.All
            .OrderBy(r => r.Type, StringComparer.Ordinal)
            .Select(r => new SegregationSetting(r, configured.TryGetValue(r.Type, out var enforced) ? enforced : r.EnforcedByDefault))];
    }

    public async Task<Result<SegregationSetting>> EnforceAsync(string resourceType, bool enforced, CancellationToken cancellationToken)
    {
        if (catalog.Find(resourceType) is not { } resource)
        {
            return Result.Failure<SegregationSetting>(SegregationErrors.ResourceNotFound);
        }

        if (await rules.FindAsync(resourceType, cancellationToken) is { } rule)
        {
            rule.Enforce(enforced);
        }
        else
        {
            rules.Add(new SegregationRule(resourceType, enforced));
        }

        await rules.SaveChangesAsync(cancellationToken);
        await securityLog.WriteAsync(
            new SecurityEvent(
                SecurityCodes.SegregationRuleChanged,
                SecurityOutcome.Succeeded,
                current.User?.Subject,
                new Dictionary<string, string?> { ["resourceType"] = resourceType, ["enforced"] = enforced ? "true" : "false" }));
        return Result.Success(new SegregationSetting(resource, enforced));
    }
}
