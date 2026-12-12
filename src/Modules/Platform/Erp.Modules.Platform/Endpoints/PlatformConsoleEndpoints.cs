using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Platform.Application.Flags;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Platform.Endpoints;

/// <summary>
/// Consola del operador de la plataforma: planes, tenants, uso y flags. Exige el rol de superadministrador; el tenant sobre
/// el que actúa va en la ruta porque el operador no pertenece a ninguno.
/// </summary>
internal static class PlatformConsoleEndpoints
{
    public const string PlansRoute = PlatformEndpoints.RoutePrefix + "/plans";
    public const string TenantsRoute = PlatformEndpoints.RoutePrefix + "/tenants";
    public const string FlagsRoute = PlatformEndpoints.RoutePrefix + "/flags";

    public static IEndpointRouteBuilder MapPlatformConsoleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var console = endpoints.MapGroup(PlatformEndpoints.RoutePrefix).WithTags("Platform console");
        Operator(console.MapGet("/plans", GetPlansAsync)).WithName("GetPlanCatalog");
        Operator(console.MapGet("/tenants", ListTenantsAsync)).WithName("ListTenants");
        Operator(console.MapGet("/tenants/{tenantId:guid}", GetTenantAsync)).WithName("GetTenant");
        Operator(console.MapGet("/tenants/{tenantId:guid}/usage", GetTenantUsageAsync)).WithName("GetTenantUsage");
        Operator(console.MapPut("/tenants/{tenantId:guid}/plan", ChangePlanAsync))
            .RequireIdempotency<ChangePlanRequest>().WithValidation<ChangePlanRequest>().WithName("ChangeTenantPlan");
        Operator(console.MapPost("/tenants/{tenantId:guid}/add-ons", AddAddOnAsync))
            .RequireIdempotency<AddTenantAddOnRequest>().WithValidation<AddTenantAddOnRequest>().WithName("AddTenantAddOn");
        Operator(console.MapDelete("/tenants/{tenantId:guid}/add-ons/{itemId:guid}", EndAddOnAsync))
            .RequireIdempotency<NoBody>().WithName("EndTenantAddOn");
        Operator(console.MapPost("/tenants/{tenantId:guid}/exceptions", AddExceptionAsync))
            .RequireIdempotency<AddEntitlementExceptionRequest>().WithValidation<AddEntitlementExceptionRequest>()
            .WithName("AddEntitlementException");
        Operator(console.MapDelete("/tenants/{tenantId:guid}/exceptions/{itemId:guid}", EndExceptionAsync))
            .RequireIdempotency<NoBody>().WithName("EndEntitlementException");
        Operator(console.MapGet("/tenants/{tenantId:guid}/flags", ListTenantFlagsAsync)).WithName("ListTenantFlags");
        Operator(console.MapPut("/tenants/{tenantId:guid}/flags/{flag}", SetTenantFlagAsync))
            .RequireIdempotency<SetTenantFlagRequest>().WithName("SetTenantFlag");
        Operator(console.MapGet("/flags", ListFlagsAsync)).WithName("ListFeatureFlags");
        Operator(console.MapPut("/flags/{flag}", SetFlagAsync))
            .RequireIdempotency<SetFlagRolloutRequest>().WithValidation<SetFlagRolloutRequest>().WithName("SetFeatureFlagRollout");
        return endpoints;
    }

    private static RouteHandlerBuilder Operator(RouteHandlerBuilder endpoint) => endpoint
        .RequireAuthorization(PlatformPolicies.SuperAdmin)
        .AllowWithoutPermission("Operación de plataforma: exige el rol superadmin, no permisos de un tenant.")
        .AllowWithoutTenant("El operador de plataforma no actúa dentro de un tenant.")
        .AddEndpointFilter(async (context, next) =>
            // Un id vacío es una ruta válida pero nunca un tenant.
            Guid.TryParse(context.HttpContext.GetRouteValue("tenantId") as string, out var tenantId) && tenantId == Guid.Empty
                ? SubscriptionErrors.TenantNotFound.ToTypedProblem()
                : await next(context));

    private static async Task<Ok<PlanCatalogResponse>> GetPlansAsync(IPlanCatalogReader plans, CancellationToken cancellationToken) =>
        TypedResults.Ok(PlanCatalogResponse.From(await plans.GetAsync(cancellationToken)));

    private static async Task<Ok<CursorPage<TenantSummaryResponse>>> ListTenantsAsync(
        string? search, [AsParameters] PageRequest page, ITenantQueries tenants, CancellationToken cancellationToken) =>
        TypedResults.Ok((await tenants.ListAsync(search, page, cancellationToken))
            .Map(t => new TenantSummaryResponse(t.Id, t.Name, t.Status, t.PlanCode, t.Region)));

    private static async Task<Results<Ok<TenantDetailResponse>, ProblemHttpResult>> GetTenantAsync(
        Guid tenantId, TenantSubscriptions subscriptions, TimeProvider clock, CancellationToken cancellationToken)
    {
        var result = await subscriptions.GetAsync(tenantId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(TenantDetailResponse.From(result.Value, clock.GetUtcNow()))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<TenantUsageResponse>, ProblemHttpResult>> GetTenantUsageAsync(
        Guid tenantId, TenantSubscriptions subscriptions, UsageReport usage, CancellationToken cancellationToken)
    {
        var tenant = await subscriptions.GetAsync(tenantId, cancellationToken);
        return tenant.IsSuccess
            ? TypedResults.Ok(TenantUsageResponse.From(tenant.Value, await usage.GetAsync(tenantId, cancellationToken)))
            : tenant.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ChangePlanAsync(
        Guid tenantId, ChangePlanRequest request, TenantSubscriptions subscriptions, CancellationToken cancellationToken) =>
        ToNoContent(await subscriptions.ChangePlanAsync(tenantId, request.Plan, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> AddAddOnAsync(
        Guid tenantId, AddTenantAddOnRequest request, TenantSubscriptions subscriptions, CancellationToken cancellationToken) =>
        ToNoContent(await subscriptions.AddAddOnAsync(
            tenantId, request.AddOn, request.Quantity!.Value, request.ValidFrom, request.ValidTo, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> EndAddOnAsync(
        Guid tenantId, Guid itemId, TenantSubscriptions subscriptions, CancellationToken cancellationToken) =>
        ToNoContent(await subscriptions.EndAsync<TenantAddOn>(tenantId, itemId, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> AddExceptionAsync(
        Guid tenantId, AddEntitlementExceptionRequest request, TenantSubscriptions subscriptions, CancellationToken cancellationToken) =>
        ToNoContent(await subscriptions.AddExceptionAsync(
            tenantId, request.Module, request.Feature, request.Reason, request.ValidFrom, request.ValidTo, cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> EndExceptionAsync(
        Guid tenantId, Guid itemId, TenantSubscriptions subscriptions, CancellationToken cancellationToken) =>
        ToNoContent(await subscriptions.EndAsync<EntitlementGrant>(tenantId, itemId, cancellationToken));

    private static async Task<Ok<FeatureFlagListResponse>> ListFlagsAsync(
        FeatureFlagAdministration flags, CancellationToken cancellationToken) =>
        TypedResults.Ok(new FeatureFlagListResponse(
            [.. (await flags.ListAsync(cancellationToken)).Select(f => new FeatureFlagResponse(f.Flag.Name, f.Flag.DescriptionKey, f.Percentage))]));

    private static async Task<Results<NoContent, ProblemHttpResult>> SetFlagAsync(
        string flag, SetFlagRolloutRequest request, FeatureFlagAdministration flags, CancellationToken cancellationToken) =>
        ToNoContent(await flags.SetPercentageAsync(flag, request.Percentage!.Value, cancellationToken));

    private static async Task<Results<Ok<TenantFlagListResponse>, ProblemHttpResult>> ListTenantFlagsAsync(
        Guid tenantId, FeatureFlagAdministration flags, CancellationToken cancellationToken)
    {
        var result = await flags.ListForTenantAsync(tenantId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(new TenantFlagListResponse(
                [.. result.Value.Select(f => new TenantFlagResponse(f.Flag.Name, f.Flag.DescriptionKey, f.Percentage, f.Decision, f.Enabled))]))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> SetTenantFlagAsync(
        Guid tenantId, string flag, SetTenantFlagRequest request, FeatureFlagAdministration flags, CancellationToken cancellationToken) =>
        ToNoContent(await flags.SetForTenantAsync(tenantId, flag, request.Enabled, cancellationToken));

    private static Results<NoContent, ProblemHttpResult> ToNoContent(Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
}

/// <summary>Body de <c>PUT /platform/tenants/{id}/plan</c>.</summary>
public sealed record ChangePlanRequest(string? Plan);

/// <summary>Body de <c>POST /platform/tenants/{id}/add-ons</c>.</summary>
/// <param name="ValidFrom">Desde cuándo; ausente = ya.</param>
/// <param name="ValidTo">Hasta cuándo; ausente = sin fecha de fin.</param>
public sealed record AddTenantAddOnRequest(
    string? AddOn, int? Quantity, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo);

/// <summary>Concede un módulo o una funcionalidad (uno de los dos) fuera del plan, con motivo y fecha de fin.</summary>
public sealed record AddEntitlementExceptionRequest(
    string? Module, string? Feature, string? Reason, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo);

public sealed record SetFlagRolloutRequest(int? Percentage);

/// <summary>Body de <c>PUT /platform/tenants/{id}/flags/{flag}</c>.</summary>
/// <param name="Enabled"><c>null</c> = sin decisión propia: sigue el porcentaje general.</param>
public sealed record SetTenantFlagRequest(bool? Enabled);

internal sealed class ChangePlanRequestValidator : AbstractValidator<ChangePlanRequest>
{
    public ChangePlanRequestValidator() => RuleFor(r => r.Plan).NotEmpty();
}

internal sealed class AddTenantAddOnRequestValidator : AbstractValidator<AddTenantAddOnRequest>
{
    public AddTenantAddOnRequestValidator()
    {
        RuleFor(r => r.AddOn).NotEmpty();
        RuleFor(r => r.Quantity).NotNull();
    }
}

internal sealed class AddEntitlementExceptionRequestValidator : AbstractValidator<AddEntitlementExceptionRequest>
{
    public AddEntitlementExceptionRequestValidator()
    {
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(EntitlementGrant.ReasonMaxLength);
        RuleFor(r => r.ValidTo).NotNull();
    }
}

internal sealed class SetFlagRolloutRequestValidator : AbstractValidator<SetFlagRolloutRequest>
{
    public SetFlagRolloutRequestValidator() => RuleFor(r => r.Percentage).NotNull();
}

/// <summary>Catálogo comercial completo.</summary>
public sealed record PlanCatalogResponse(
    IReadOnlyList<ProductModuleResponse> Modules,
    IReadOnlyList<ProductFeatureResponse> Features,
    IReadOnlyList<PlanResponse> Plans,
    IReadOnlyList<AddOnResponse> AddOns)
{
    internal static PlanCatalogResponse From(PlanCatalog catalog) => new(
        [.. catalog.Modules.Select(m => new ProductModuleResponse(m.Code, m.NameKey, m.IsCore))],
        [.. catalog.Features.Select(f => new ProductFeatureResponse(f.Code, f.ModuleCode, f.NameKey))],
        [.. catalog.Plans.Select(p => new PlanResponse(
            p.Code,
            p.NameKey,
            [.. p.Modules.Select(m => m.ModuleCode)],
            [.. p.Features.Select(f => f.FeatureCode)],
            new IncludedLimits(p.MaxCompanies, p.MaxBranches, p.IncludedFiscalDocuments, p.IncludedUsers, p.IncludedStorageBytes)))],
        [.. catalog.AddOns.Select(a => new AddOnResponse(a.Code, a.NameKey, a.ModuleCode))]);
}

/// <summary>Módulo del catálogo comercial.</summary>
/// <param name="IsCore">Incluido siempre.</param>
public sealed record ProductModuleResponse(string Code, string NameKey, bool IsCore);

public sealed record ProductFeatureResponse(string Code, string ModuleCode, string NameKey);

public sealed record PlanResponse(
    string Code, string NameKey, IReadOnlyList<string> Modules, IReadOnlyList<string> Features, IncludedLimits Included);

public sealed record AddOnResponse(string Code, string NameKey, string? ModuleCode);

public sealed record TenantSummaryResponse(Guid Id, string Name, string Status, string PlanCode, string Region);

/// <summary>Tenant con su contrato y lo que puede usar.</summary>
/// <param name="Modules">Lo que puede usar ahora, ya sumado todo.</param>
public sealed record TenantDetailResponse(
    Guid Id,
    string Name,
    string Status,
    string Region,
    string? PlanCode,
    IReadOnlyList<string> Modules,
    IReadOnlyList<string> Features,
    IncludedLimits Included,
    IReadOnlyList<PlanPeriodResponse> PlanHistory,
    IReadOnlyList<TenantAddOnResponse> AddOns,
    IReadOnlyList<EntitlementExceptionResponse> Exceptions)
{
    internal static TenantDetailResponse From(TenantSubscriptionDetails details, DateTimeOffset now) => new(
        details.Tenant.Id,
        details.Tenant.Name,
        TenantStatusNames.ToName(details.Tenant.Status),
        details.Tenant.Region,
        details.PlanCode,
        [.. details.Entitlements.Modules.Order(StringComparer.Ordinal)],
        [.. details.Entitlements.Features.Order(StringComparer.Ordinal)],
        details.Entitlements.Included,
        [.. details.Contract.Subscriptions.Select(s => new PlanPeriodResponse(
            details.Catalog.Plans.Single(p => p.Id == s.PlanId).Code, s.ValidFrom, s.ValidTo))],
        [.. details.Contract.AddOns.Select(a => new TenantAddOnResponse(
            a.Id, a.AddOnCode, a.Quantity, a.ValidFrom, a.ValidTo, EntitledStatus.Of(a, now)))],
        [.. details.Contract.Exceptions.Select(e => new EntitlementExceptionResponse(
            e.Id, e.ModuleCode, e.FeatureCode, e.Reason, e.ValidFrom, e.ValidTo, EntitledStatus.Of(e, now)))]);
}

public sealed record PlanPeriodResponse(string PlanCode, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo);

/// <summary>Complemento contratado.</summary>
/// <param name="Status"><c>active</c>, <c>scheduled</c> o <c>ended</c>.</param>
public sealed record TenantAddOnResponse(
    Guid Id, string AddOnCode, int Quantity, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo, string Status);

/// <summary>Módulo o funcionalidad fuera del plan.</summary>
/// <param name="Status"><c>active</c>, <c>scheduled</c> o <c>ended</c>.</param>
public sealed record EntitlementExceptionResponse(
    Guid Id, string? ModuleCode, string? FeatureCode, string Reason, DateTimeOffset ValidFrom, DateTimeOffset? ValidTo, string Status);

internal static class EntitledStatus
{
    public static string Of(Entitled item, DateTimeOffset now) =>
        item.IsActive(now) ? "active" : item.ValidFrom > now && item.ValidTo != item.ValidFrom ? "scheduled" : "ended";
}

/// <summary>Consumo de los últimos meses, del actual al más antiguo.</summary>
public sealed record TenantUsageResponse(string? PlanCode, IReadOnlyList<MetricUsageResponse> Metrics)
{
    internal static TenantUsageResponse From(TenantSubscriptionDetails tenant, IReadOnlyList<MetricUsage> usage) => new(
        tenant.PlanCode,
        [.. usage.Select(m => new MetricUsageResponse(
            m.Metric, m.Included, [.. m.Months.Select(u => new UsageMonthResponse(u.Period, u.Value, u.AlertedAt))]))]);
}

/// <summary>Consumo de una métrica, por mes.</summary>
/// <param name="Included">Incluido ahora; <c>null</c> = sin límite.</param>
public sealed record MetricUsageResponse(string Metric, long? Included, IReadOnlyList<UsageMonthResponse> Months);

/// <summary>Consumo de un mes.</summary>
/// <param name="Period">Día 1 del mes (UTC).</param>
/// <param name="AlertedAt">Cuándo se avisó de que llegaba a lo incluido.</param>
public sealed record UsageMonthResponse(DateOnly Period, long Value, DateTimeOffset? AlertedAt);

public sealed record FeatureFlagListResponse(IReadOnlyList<FeatureFlagResponse> Flags);

public sealed record FeatureFlagResponse(string Name, string DescriptionKey, int Percentage);

public sealed record TenantFlagListResponse(IReadOnlyList<TenantFlagResponse> Flags);

/// <summary>Feature flag visto desde un tenant.</summary>
/// <param name="Decision">Decisión para este tenant; <c>null</c> = sigue el porcentaje.</param>
/// <param name="Enabled">Cómo lo ve el tenant.</param>
public sealed record TenantFlagResponse(string Name, string DescriptionKey, int Percentage, bool? Decision, bool Enabled);
