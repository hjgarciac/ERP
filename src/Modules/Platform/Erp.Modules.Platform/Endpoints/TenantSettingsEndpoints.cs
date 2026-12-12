using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Parameters;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Application.Parameters;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Application.Usage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Platform.Endpoints;

/// <summary>Panel del administrador del tenant: parámetros de los módulos y consumo del plan.</summary>
internal static class TenantSettingsEndpoints
{
    public const string ParametersRoute = PlatformEndpoints.RoutePrefix + "/parameters";
    public const string UsageRoute = PlatformEndpoints.RoutePrefix + "/usage";

    public static IEndpointRouteBuilder MapTenantSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var parameters = endpoints.MapGroup(ParametersRoute).WithTags("Parameters");
        parameters.MapGet("/", ListAsync).RequirePermission(PlatformPermissions.ParametersRead).WithName("ListParameters");
        parameters.MapGet("/{key}/history", GetHistoryAsync)
            .RequirePermission(PlatformPermissions.ParametersRead).WithName("GetParameterHistory");
        parameters.MapPut("/{key}", SetAsync)
            .RequirePermission(PlatformPermissions.ParametersManage)
            .RequireIdempotency<SetParameterRequest>()
            .WithName("SetParameter");

        endpoints.MapGet(UsageRoute, GetUsageAsync)
            .RequirePermission(PlatformPermissions.UsageRead)
            .RequireFeatureFlag(PlatformFlags.TenantUsage)
            .WithTags("Usage")
            .WithName("GetOwnUsage");
        return endpoints;
    }

    private static async Task<Results<Ok<ParameterListResponse>, ProblemHttpResult>> ListAsync(
        Guid? companyId, Guid? branchId, ParameterAdministration parameters, CancellationToken cancellationToken)
    {
        var result = await parameters.ListAsync(companyId, branchId, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(new ParameterListResponse([.. result.Value.Select(ParameterResponse.From)]))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ParameterResponse>, ProblemHttpResult>> SetAsync(
        string key, SetParameterRequest request, ParameterAdministration parameters, CancellationToken cancellationToken)
    {
        var result = await parameters.SetAsync(key, request.CompanyId, request.BranchId, request.Value, request.ValueId, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ParameterResponse.From(result.Value)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ParameterHistoryResponse>, ProblemHttpResult>> GetHistoryAsync(
        string key, Guid? companyId, Guid? branchId, ParameterAdministration parameters, IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        var result = await parameters.GetHistoryAsync(key, companyId, branchId, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.ToTypedProblem();
        }

        var names = await users.GetDisplayNamesAsync(
            [.. result.Value.SelectMany(c => new[] { c.SetBy, c.ClosedBy }).OfType<Guid>().Distinct()], cancellationToken);
        return TypedResults.Ok(new ParameterHistoryResponse([.. result.Value.Select(c => new ParameterChangeResponse(
            c.Value,
            c.ValidFrom,
            names.GetValueOrDefault(c.SetBy),
            c.ValidTo,
            c.ClosedBy is { } closedBy ? names.GetValueOrDefault(closedBy) : null))]));
    }

    private static async Task<Results<Ok<TenantUsageResponse>, ProblemHttpResult>> GetUsageAsync(
        ITenantContext tenant, TenantSubscriptions subscriptions, UsageReport usage, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId!.Value;
        var details = await subscriptions.GetAsync(tenantId, cancellationToken);
        return details.IsSuccess
            ? TypedResults.Ok(TenantUsageResponse.From(details.Value, await usage.GetAsync(tenantId, cancellationToken)))
            : details.Error.ToTypedProblem();
    }
}

/// <summary>Body de <c>PUT /platform/parameters/{key}</c>.</summary>
/// <param name="CompanyId">Empresa; obligatoria si se indica sucursal.</param>
/// <param name="BranchId">Sucursal.</param>
/// <param name="Value">Valor en formato invariante; <c>null</c> = quitarlo de este nivel y heredar.</param>
/// <param name="ValueId">El <c>valueId</c> que devolvió la lista; si ya cambió, 409.</param>
public sealed record SetParameterRequest(Guid? CompanyId, Guid? BranchId, string? Value, Guid? ValueId);

public sealed record ParameterListResponse(IReadOnlyList<ParameterResponse> Parameters);

/// <summary>Parámetro con el valor que rige en el nivel consultado.</summary>
/// <param name="Key"><c>modulo.grupo.nombre</c>.</param>
/// <param name="Module">Módulo que lo declara.</param>
/// <param name="NameKey">Clave de traducción del nombre.</param>
/// <param name="Kind"><c>boolean</c>, <c>integer</c>, <c>decimal</c>, <c>text</c> o <c>choice</c>.</param>
/// <param name="Level">Nivel más concreto en el que se puede fijar: <c>tenant</c>, <c>company</c> o <c>branch</c>.</param>
/// <param name="Value">Valor que rige en el nivel consultado.</param>
/// <param name="Source">Nivel del que sale; <c>null</c> = valor por defecto.</param>
/// <param name="ValueId">Valor fijado en ese mismo nivel; <c>null</c> si lo hereda.</param>
public sealed record ParameterResponse(
    string Key,
    string Module,
    string NameKey,
    string Kind,
    string Level,
    string Value,
    string DefaultValue,
    string? Source,
    Guid? ValueId,
    string? Minimum,
    string? Maximum,
    IReadOnlyList<string> Options)
{
    internal static ParameterResponse From(ParameterSetting setting) => new(
        setting.Definition.Key,
        setting.Definition.Module,
        setting.Definition.NameKey,
        setting.Definition.Kind switch
        {
            ParameterKind.Boolean => "boolean",
            ParameterKind.WholeNumber => "integer",
            ParameterKind.DecimalNumber => "decimal",
            ParameterKind.Choice => "choice",
            _ => "text",
        },
        LevelName(setting.Definition.Level),
        setting.Value,
        setting.Definition.DefaultText,
        setting.Source is { } source ? LevelName(source) : null,
        setting.ValueId,
        setting.Definition.Minimum,
        setting.Definition.Maximum,
        setting.Definition.Options);

    private static string LevelName(ParameterLevel level) => level switch
    {
        ParameterLevel.Branch => "branch",
        ParameterLevel.Company => "company",
        _ => "tenant",
    };
}

public sealed record ParameterHistoryResponse(IReadOnlyList<ParameterChangeResponse> Changes);

/// <summary>Valor que tuvo un parámetro y entre qué fechas.</summary>
/// <param name="SetBy">Nombre de quien lo fijó, si sigue registrado.</param>
/// <param name="ClosedBy">Nombre de quien lo cambió o lo quitó.</param>
public sealed record ParameterChangeResponse(
    string Value, DateTimeOffset ValidFrom, string? SetBy, DateTimeOffset? ValidTo, string? ClosedBy);
