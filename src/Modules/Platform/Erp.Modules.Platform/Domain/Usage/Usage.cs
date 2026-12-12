using Erp.SharedKernel.Domain;

namespace Erp.Modules.Platform.Domain.Usage;

/// <summary>Consumo de un mes (<see cref="Period"/> es su día 1, en UTC).</summary>
public sealed class UsageCounter : ITenantOwned
{
    public Guid TenantId { get; private set; }

    public DateOnly Period { get; private set; }

    public string Metric { get; private set; } = string.Empty;

    public long Value { get; private set; }
}

/// <summary>Usuario ya contado como activo en un mes.</summary>
public sealed class UsageActiveUser : ITenantOwned
{
    public Guid TenantId { get; private set; }

    public DateOnly Period { get; private set; }

    public Guid UserId { get; private set; }
}

/// <summary>Aviso de que el consumo del mes llegó al umbral. Uno por mes y consumo.</summary>
public sealed class UsageAlert : ITenantOwned
{
    public Guid TenantId { get; private set; }

    public DateOnly Period { get; private set; }

    public string Metric { get; private set; } = string.Empty;

    /// <summary>Consumo en el momento del aviso.</summary>
    public long Value { get; private set; }

    /// <summary>Lo incluido en ese momento.</summary>
    public long Included { get; private set; }

    public DateTimeOffset RaisedAt { get; private set; }
}
