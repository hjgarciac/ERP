using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Organization.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Organization.Endpoints;

/// <summary>Configuración de las series. No hay endpoint para tomar números: solo se toman al emitir un documento.</summary>
internal static class NumberingEndpoints
{
    public const string Route = OrganizationEndpoints.Route + "/numbering-series";

    public static void MapNumberingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var series = endpoints.MapGroup(Route).WithTags("Numbering");
        series.MapGet("/", ListAsync).RequirePermissionInAnyScope(OrganizationPermissions.NumberingRead).WithName("ListNumberingSeries");
        series.MapGet("/alerts", ListAlertsAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.NumberingRead).WithName("ListNumberingAlerts");
        series.MapPost("/", CreateAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.NumberingManage)
            .RequireIdempotency<SaveNumberingSeriesRequest>()
            .WithValidation<SaveNumberingSeriesRequest>()
            .WithName("CreateNumberingSeries");
        series.MapPut("/{seriesId:guid}", UpdateAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.NumberingManage)
            .RequireIdempotency<SaveNumberingSeriesRequest>()
            .WithValidation<SaveNumberingSeriesRequest>()
            .WithName("UpdateNumberingSeries");
    }

    private static async Task<Ok<CursorPage<NumberingSeriesResponse>>> ListAsync(
        Guid? branchId, [AsParameters] PageRequest page, OrganizationQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListSeriesAsync(branchId, page, cancellationToken)).Map(NumberingSeriesResponse.From));

    private static async Task<Ok<NumberingAlertsResponse>> ListAlertsAsync(
        IAccessControl access, NumberingWatch watch, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(OrganizationPermissions.NumberingRead, DataScopeKind.Branch, cancellationToken);
        var alerts = await watch.ListAlertsAsync(cancellationToken);
        return TypedResults.Ok(new NumberingAlertsResponse(
            [.. alerts.Where(s => allowed.Contains(s.Series.BranchId)).Select(NumberingSeriesResponse.From)]));
    }

    private static async Task<Results<Created<NumberingSeriesResponse>, ProblemHttpResult>> CreateAsync(
        SaveNumberingSeriesRequest request, IAccessControl access, SeriesAdministration administration, INumberingSeriesRepository repository,
        CancellationToken cancellationToken)
    {
        if (request.BranchId is not { } branchId)
        {
            return OrganizationErrors.BranchNotFound.ToTypedProblem();
        }

        var allowed = await access.AuthorizeAsync(
            OrganizationPermissions.NumberingManage, new DataScopeRef(DataScopeKind.Branch, branchId), cancellationToken);
        var result = allowed.IsSuccess
            ? await administration.CreateAsync(branchId, request.ToDetails(), cancellationToken)
            : Result.Failure<NumberingSeries>(allowed.Error);
        return result.IsSuccess
            ? TypedResults.Created($"{Route}/{result.Value.Id}", await RespondAsync(result.Value, repository, cancellationToken))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<NumberingSeriesResponse>, ProblemHttpResult>> UpdateAsync(
        Guid seriesId, SaveNumberingSeriesRequest request, IAccessControl access, SeriesAdministration administration,
        INumberingSeriesRepository repository, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(seriesId, cancellationToken) is not { } series)
        {
            return NumberingErrors.NotFound.ToTypedProblem();
        }

        var allowed = await access.AuthorizeAsync(
            OrganizationPermissions.NumberingManage, new DataScopeRef(DataScopeKind.Branch, series.BranchId), cancellationToken);
        var result = allowed.IsSuccess
            ? await administration.UpdateAsync(seriesId, request.ToDetails(), request.Version, cancellationToken)
            : Result.Failure<NumberingSeries>(allowed.Error);
        return result.IsSuccess
            ? TypedResults.Ok(await RespondAsync(result.Value, repository, cancellationToken))
            : result.Error.ToTypedProblem();
    }

    private static async Task<NumberingSeriesResponse> RespondAsync(
        NumberingSeries series, INumberingSeriesRepository repository, CancellationToken cancellationToken) =>
        NumberingSeriesResponse.From(new SeriesStatus(
            series, (await repository.GetTodayAsync([series.BranchId], cancellationToken))[series.BranchId]));
}
