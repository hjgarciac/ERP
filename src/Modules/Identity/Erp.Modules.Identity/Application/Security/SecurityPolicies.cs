using Erp.BuildingBlocks.Auditing;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Security;

namespace Erp.Modules.Identity.Application.Security;

internal sealed class SecurityPolicies(
    ISecurityPolicyRepository policies, IIntegrationEventPublisher events, IUserContext current, ISecurityLog securityLog)
{
    public async Task<SecurityPolicy> GetAsync(CancellationToken cancellationToken) =>
        await policies.FindAsync(cancellationToken) ?? SecurityPolicy.CreateDefault();

    /// <summary>
    /// Exige (o deja de exigir) segundo factor a todo el tenant. El worker lo refleja en cada cuenta; quien ya tiene una
    /// sesión abierta lo configura la próxima vez que inicie sesión.
    /// </summary>
    public async Task<SecurityPolicy> RequireMfaAsync(bool required, CancellationToken cancellationToken)
    {
        var policy = await policies.FindAsync(cancellationToken);
        if (policy is null)
        {
            policy = SecurityPolicy.CreateDefault();
            policies.Add(policy);
        }

        if (!policy.RequireMfa(required))
        {
            return policy;
        }

        events.Publish(new SecurityPolicyChanged());
        await policies.SaveChangesAsync(cancellationToken);
        await securityLog.WriteAsync(
            new SecurityEvent(
                SecurityCodes.MfaPolicyChanged,
                SecurityOutcome.Succeeded,
                current.User?.Subject,
                new Dictionary<string, string?> { ["mfaRequired"] = required ? "true" : "false" }),
            cancellationToken);
        return policy;
    }
}
