using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Subscriptions;

/// <summary>Errores de planes y suscripciones. Sus códigos son contrato público.</summary>
public static class SubscriptionErrors
{
    public static readonly Error TenantNotFound = Error.NotFound("platform.tenant.not_found", "El tenant no existe.");

    public static readonly Error PlanNotFound = Error.Validation("platform.plan.not_found", "El plan no existe.");

    public static readonly Error AddOnNotFound = Error.Validation("platform.add_on.not_found", "El complemento no existe.");

    public static readonly Error ProductNotFound =
        Error.Validation("platform.subscription.product_not_found", "El módulo o la funcionalidad no existe.");

    public static readonly Error ItemNotFound =
        Error.NotFound("platform.subscription.item_not_found", "El complemento o la excepción no existe en este tenant.");

    public static readonly Error AlreadyEnded =
        Error.Conflict("platform.subscription.already_ended", "Ya había terminado.");

    public static readonly Error PeriodInvalid = Error.Validation(
        "platform.subscription.period_invalid",
        "La fecha de fin debe ser futura y posterior al inicio; en una excepción es obligatoria.");

    public static readonly Error QuantityInvalid = Error.Validation(
        "platform.subscription.quantity_invalid", $"La cantidad debe estar entre 1 y {TenantAddOn.MaxQuantity}.");

    public static readonly Error ExceptionTargetInvalid =
        Error.Validation("platform.subscription.exception_target_invalid", "Indica un módulo o una funcionalidad, no ambos.");

    public static readonly Error ReasonInvalid = Error.Validation(
        "platform.subscription.reason_invalid", $"El motivo es obligatorio (máximo {EntitlementGrant.ReasonMaxLength} caracteres).");
}
