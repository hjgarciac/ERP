using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Subscriptions;

/// <summary>Algo contratado durante un periodo: desde <see cref="ValidFrom"/> hasta antes de <see cref="ValidTo"/>.</summary>
public abstract class Entitled : TenantOwnedEntity<Guid>
{
    private protected Entitled(Guid id, DateTimeOffset validFrom, DateTimeOffset? validTo)
        : base(id)
    {
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public DateTimeOffset ValidFrom { get; private set; }

    /// <summary><c>null</c> = sin fecha de fin.</summary>
    public DateTimeOffset? ValidTo { get; private set; }

    public bool IsActive(DateTimeOffset at) => ValidFrom <= at && (ValidTo is not { } end || end > at);

    /// <summary>Termina ahora. Lo que aún no había empezado queda sin efecto.</summary>
    public Result End(DateTimeOffset now)
    {
        if (ValidTo is { } end && end <= now)
        {
            return Result.Failure(SubscriptionErrors.AlreadyEnded);
        }

        ValidTo = ValidFrom > now ? ValidFrom : now;
        return Result.Success();
    }

    private protected static bool IsValidPeriod(DateTimeOffset from, DateTimeOffset? to, DateTimeOffset now) =>
        to is not { } end || (end > from && end > now);
}

/// <summary>Plan del tenant en un periodo. Cambiar de plan cierra el periodo y abre otro: queda el historial.</summary>
public sealed class Subscription : Entitled
{
    private Subscription(Guid id, Guid planId, DateTimeOffset validFrom, DateTimeOffset? validTo)
        : base(id, validFrom, validTo) => PlanId = planId;

    public Guid PlanId { get; private set; }

    public static Subscription Start(Guid planId, DateTimeOffset now) => new(Guid.CreateVersion7(now), planId, now, null);
}

/// <summary>Unidades de un complemento contratadas por el tenant.</summary>
public sealed class TenantAddOn : Entitled
{
    public const int MaxQuantity = 10_000;

    private TenantAddOn(Guid id, string addOnCode, int quantity, DateTimeOffset validFrom, DateTimeOffset? validTo)
        : base(id, validFrom, validTo)
    {
        AddOnCode = addOnCode;
        Quantity = quantity;
    }

    public string AddOnCode { get; private set; }

    public int Quantity { get; private set; }

    public static Result<TenantAddOn> Create(string addOnCode, int quantity, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        if (quantity is < 1 or > MaxQuantity)
        {
            return Result.Failure<TenantAddOn>(SubscriptionErrors.QuantityInvalid);
        }

        var start = from ?? now;
        return IsValidPeriod(start, to, now)
            ? Result.Success(new TenantAddOn(Guid.CreateVersion7(now), addOnCode, quantity, start, to))
            : Result.Failure<TenantAddOn>(SubscriptionErrors.PeriodInvalid);
    }
}

/// <summary>
/// Módulo o funcionalidad que el tenant tiene fuera de su plan (prueba, promoción). Siempre con motivo y fecha de fin: lo
/// permanente es un plan o un complemento.
/// </summary>
public sealed class EntitlementGrant : Entitled
{
    public const int ReasonMaxLength = 300;

    private EntitlementGrant(
        Guid id, string? moduleCode, string? featureCode, string reason, DateTimeOffset validFrom, DateTimeOffset? validTo)
        : base(id, validFrom, validTo)
    {
        ModuleCode = moduleCode;
        FeatureCode = featureCode;
        Reason = reason;
    }

    public string? ModuleCode { get; private set; }

    public string? FeatureCode { get; private set; }

    public string Reason { get; private set; }

    public static Result<EntitlementGrant> Create(
        string? moduleCode, string? featureCode, string? reason, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        if (moduleCode is null == featureCode is null)
        {
            return Result.Failure<EntitlementGrant>(SubscriptionErrors.ExceptionTargetInvalid);
        }

        if (reason?.Trim() is not { Length: > 0 and <= ReasonMaxLength } text)
        {
            return Result.Failure<EntitlementGrant>(SubscriptionErrors.ReasonInvalid);
        }

        var start = from ?? now;
        return to is not null && IsValidPeriod(start, to, now)
            ? Result.Success(new EntitlementGrant(Guid.CreateVersion7(now), moduleCode, featureCode, text, start, to))
            : Result.Failure<EntitlementGrant>(SubscriptionErrors.PeriodInvalid);
    }
}
