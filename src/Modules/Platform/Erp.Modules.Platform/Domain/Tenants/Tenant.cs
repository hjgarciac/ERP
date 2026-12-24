using System.Text.RegularExpressions;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Tenants;

/// <summary>
/// Tenant del catálogo de plataforma. No pertenece a un tenant (es el tenant): vive en la base de plataforma, sin RLS.
/// </summary>
public sealed partial class Tenant : AggregateRoot<Guid>
{
    private Tenant(Guid id, string name, Guid planId, string shardKey, string region, bool isTest)
        : base(id)
    {
        Name = name;
        PlanId = planId;
        ShardKey = shardKey;
        Region = region;
        IsTest = isTest;
        Status = TenantStatus.Provisioning;
    }

    public string Name { get; private set; }

    public TenantStatus Status { get; private set; }

    /// <summary>Plan vigente; su historial está en las suscripciones del tenant.</summary>
    public Guid PlanId { get; private set; }

    /// <summary>Última migración aplicada a la base del tenant (la anota Erp.Migrator).</summary>
    public string? SchemaVersion { get; private set; }

    public string ShardKey { get; private set; }

    /// <summary>Región de residencia de datos (p. ej. <c>us-east-1</c>); la elige la operación, no el país.</summary>
    public string Region { get; private set; }

    /// <summary>
    /// De prueba o de demostración: nada de lo que emite es de verdad y puede usar proveedores simulados. Se decide en el alta y
    /// no cambia: convertirlo en real mezclaría documentos simulados con los de verdad.
    /// </summary>
    public bool IsTest { get; private set; }

    /// <summary>Alta en estado <see cref="TenantStatus.Provisioning"/>: aún no puede usar la aplicación.</summary>
    public static Result<Tenant> Register(string name, Guid planId, string shardKey, string region, bool isTest = false)
    {
        name = name?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            return Result.Failure<Tenant>(PlatformErrors.NameRequired);
        }

        if (name.Length > PlatformErrors.NameMaxLength)
        {
            return Result.Failure<Tenant>(PlatformErrors.NameTooLong);
        }

        if (planId == Guid.Empty)
        {
            return Result.Failure<Tenant>(PlatformErrors.PlanRequired);
        }

        if (!IsValidShardKey(shardKey))
        {
            return Result.Failure<Tenant>(PlatformErrors.ShardKeyInvalid);
        }

        region = region?.Trim() ?? string.Empty;
        if (!RegionPattern().IsMatch(region))
        {
            return Result.Failure<Tenant>(PlatformErrors.RegionInvalid);
        }

        return Result.Success(new Tenant(Guid.CreateVersion7(), name, planId, shardKey, region, isTest));
    }

    public static bool IsValidShardKey(string? shardKey) => shardKey is not null && ShardKeyPattern().IsMatch(shardKey);

    public Result Activate() => Transition(TenantStatus.Provisioning, TenantStatus.Active);

    public Result MarkProvisioningFailed() => Transition(TenantStatus.Provisioning, TenantStatus.ProvisioningFailed);

    public Result Suspend() => Transition(TenantStatus.Active, TenantStatus.Suspended);

    /// <summary>Quien llama abre además el nuevo periodo de suscripción, en la misma transacción.</summary>
    public void ChangePlan(Guid planId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(planId, Guid.Empty);
        PlanId = planId;
    }

    public void RecordSchemaVersion(string schemaVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaVersion);
        SchemaVersion = schemaVersion;
    }

    private Result Transition(TenantStatus from, TenantStatus to)
    {
        if (Status != from)
        {
            return Result.Failure(PlatformErrors.InvalidTransition);
        }

        Status = to;
        return Result.Success();
    }

    [GeneratedRegex("^[a-z0-9_]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShardKeyPattern();

    [GeneratedRegex("^[a-z0-9-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex RegionPattern();
}
