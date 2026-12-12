using Erp.SharedKernel.Domain;

namespace Erp.Modules.Identity.Domain.Security;

/// <summary>Decisión del tenant sobre "quien crea no aprueba" para un tipo de documento. Sin fila rige lo declarado en código.</summary>
public sealed class SegregationRule : ITenantOwned
{
    public const int ResourceTypeMaxLength = 100;

    public SegregationRule(string resourceType, bool enforced)
    {
        ResourceType = resourceType;
        Enforced = enforced;
    }

    public Guid TenantId { get; private set; }

    public string ResourceType { get; private set; }

    public bool Enforced { get; private set; }

    public void Enforce(bool enforced) => Enforced = enforced;
}
