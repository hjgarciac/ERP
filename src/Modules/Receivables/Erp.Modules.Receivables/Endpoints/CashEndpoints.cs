using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Domain;
using Erp.Modules.Receivables.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Receivables.Endpoints;

/// <summary>
/// Cajas y turnos (ADR-0033). Un cajero solo abre y mueve su propio turno; el de otro "no existe" para él, salvo que tenga el
/// permiso de ver los de su sucursal.
/// </summary>
internal static class CashEndpoints
{
    public const string RegistersRoute = ReceivablesEndpoints.RoutePrefix + "/cash-registers";
    public const string SessionsRoute = ReceivablesEndpoints.RoutePrefix + "/cash-sessions";

    public static IEndpointRouteBuilder MapCashEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var registers = endpoints.MapGroup(RegistersRoute).WithTags("Cash");
        registers.MapGet("/", async (Guid? branchId, bool? active, [AsParameters] PageRequest page, CashQueries queries, CancellationToken ct) =>
                TypedResults.Ok((await queries.ListRegistersAsync(branchId, active, page, ct)).Map(CashRegisterResponse.From)))
            .RequirePermissionInAnyScope(ReceivablesPermissions.CashRegisterRead).WithName("ListCashRegisters");
        registers.MapPost("/", CreateRegisterAsync)
            .Writes<CreateCashRegisterRequest>(ReceivablesPermissions.CashRegisterManage).WithName("CreateCashRegister");
        registers.MapPut("/{id:guid}", UpdateRegisterAsync)
            .Writes<UpdateCashRegisterRequest>(ReceivablesPermissions.CashRegisterManage).WithName("UpdateCashRegister");

        var sessions = endpoints.MapGroup(SessionsRoute).WithTags("Cash");
        sessions.MapGet("/", ListSessionsAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.CashSessionRead).WithName("ListCashSessions");
        sessions.MapGet("/{id:guid}", GetSessionAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.CashSessionRead).WithName("GetCashSession");
        sessions.MapGet("/current", GetCurrentAsync)
            .RequirePermissionInAnyScope(ReceivablesPermissions.CashSessionOperate).WithName("GetCurrentCashSession");
        sessions.MapPost("/", OpenAsync)
            .Writes<OpenCashSessionRequest>(ReceivablesPermissions.CashSessionOperate).WithName("OpenCashSession");
        sessions.MapPost("/{id:guid}/movements", MoveAsync)
            .Writes<CashMovementRequest>(ReceivablesPermissions.CashSessionOperate).WithName("CreateCashMovement");
        sessions.MapPost("/{id:guid}/close", CloseAsync)
            .Writes<CloseCashSessionRequest>(ReceivablesPermissions.CashSessionOperate).WithName("CloseCashSession");
        sessions.MapPost("/{id:guid}/review", ReviewAsync)
            .Writes<ReviewCashSessionRequest>(ReceivablesPermissions.CashSessionReview).WithName("ReviewCashSession");
        return endpoints;
    }

    private static async Task<Results<Created<CashRegisterResponse>, ProblemHttpResult>> CreateRegisterAsync(
        CreateCashRegisterRequest request, CashDesk desk, CashQueries queries, CancellationToken cancellationToken)
    {
        var created = await desk.CreateRegisterAsync(request.BranchId, request.Code, request.Name, request.IsActive, cancellationToken);
        return created.IsSuccess
            ? TypedResults.Created(
                $"{RegistersRoute}/{created.Value}", CashRegisterResponse.From(await queries.GetRegisterAsync(created.Value, cancellationToken)))
            : created.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CashRegisterResponse>, ProblemHttpResult>> UpdateRegisterAsync(
        Guid id, UpdateCashRegisterRequest request, CashDesk desk, CashQueries queries, CancellationToken cancellationToken)
    {
        var updated = await desk.UpdateRegisterAsync(
            id, request.Code, request.Name, request.IsActive, request.RowVersion!.Value, cancellationToken);
        return updated.IsSuccess
            ? TypedResults.Ok(CashRegisterResponse.From(await queries.GetRegisterAsync(id, cancellationToken)))
            : updated.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CursorPage<CashSessionSummaryResponse>>, ProblemHttpResult>> ListSessionsAsync(
        Guid? branchId, Guid? registerId, Guid? cashierId, string? status, [AsParameters] PageRequest page, CashQueries queries,
        IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        var wanted = ReceivablesNames.ReadSessionStatus(status);
        if (status is not null && wanted is null)
        {
            return CommonErrors.InvalidRequest.ToTypedProblem();
        }

        var found = await queries.ListSessionsAsync(new CashSessionFilter(branchId, registerId, cashierId, wanted), page, cancellationToken);
        var cashiers = found.Items.Select(v => v.Session.CashierId).Distinct().ToList();
        var names = cashiers.Count == 0 ? new Dictionary<Guid, string>() : await users.GetDisplayNamesAsync(cashiers, cancellationToken);
        return TypedResults.Ok(found.Map(v => CashSessionSummaryResponse.From(v, names.GetValueOrDefault(v.Session.CashierId))));
    }

    private static async Task<Results<Ok<CashSessionResponse>, ProblemHttpResult>> GetSessionAsync(
        Guid id, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken) =>
        await queries.FindSessionAsync(id, cancellationToken) is { } view
            ? TypedResults.Ok(await ResponseAsync(view, users, cancellationToken))
            : ReceivablesErrors.SessionNotFound.ToTypedProblem();

    /// <summary>El turno abierto de quien llama; 204 si no tiene.</summary>
    private static async Task<Results<Ok<CashSessionResponse>, NoContent>> GetCurrentAsync(
        CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken) =>
        await queries.FindOwnOpenAsync(cancellationToken) is { } view
            ? TypedResults.Ok(await ResponseAsync(view, users, cancellationToken))
            : TypedResults.NoContent();

    private static async Task<Results<Created<CashSessionResponse>, ProblemHttpResult>> OpenAsync(
        OpenCashSessionRequest request, CashDesk desk, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        var opened = await desk.OpenAsync(
            request.RegisterId, [.. (request.Opening ?? []).Select(a => Amount(a.Currency, a.Amount))], cancellationToken);
        return opened.IsSuccess
            ? TypedResults.Created(
                $"{SessionsRoute}/{opened.Value}",
                await ResponseAsync((await queries.FindSessionAsync(opened.Value, cancellationToken))!, users, cancellationToken))
            : opened.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CashSessionResponse>, ProblemHttpResult>> MoveAsync(
        Guid id, CashMovementRequest request, CashDesk desk, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        var moved = await desk.MoveAsync(
            id, ReceivablesNames.ReadCashKind(request.Kind)!.Value, request.Concept, Amount(request.Currency, request.Amount), request.Note,
            cancellationToken);
        return await SessionAsync(moved, id, queries, users, cancellationToken);
    }

    private static async Task<Results<Ok<CashSessionResponse>, ProblemHttpResult>> CloseAsync(
        Guid id, CloseCashSessionRequest request, CashDesk desk, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken) =>
        await SessionAsync(
            await desk.CloseAsync(id, [.. request.Counts.Select(a => Amount(a.Currency, a.Amount))], request.Note, cancellationToken),
            id, queries, users, cancellationToken);

    private static async Task<Results<Ok<CashSessionResponse>, ProblemHttpResult>> ReviewAsync(
        Guid id, ReviewCashSessionRequest request, CashDesk desk, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken) =>
        await SessionAsync(await desk.ReviewAsync(id, request.Note, cancellationToken), id, queries, users, cancellationToken);

    /// <summary>El turno como quedó, o el error.</summary>
    private static async Task<Results<Ok<CashSessionResponse>, ProblemHttpResult>> SessionAsync(
        Result<Guid> done, Guid id, CashQueries queries, IIdentityUsersApi users, CancellationToken cancellationToken) =>
        done.IsSuccess
            ? TypedResults.Ok(await ResponseAsync((await queries.FindSessionAsync(id, cancellationToken))!, users, cancellationToken))
            : done.Error.ToTypedProblem();

    private static CashAmountInput Amount(string? currency, decimal amount) => new(currency?.ToUpperInvariant(), amount);

    private static async Task<CashSessionResponse> ResponseAsync(CashSessionView view, IIdentityUsersApi users, CancellationToken cancellationToken)
    {
        List<Guid> people = [view.Session.CashierId];
        if (view.Session.ReviewedBy is { } reviewer)
        {
            people.Add(reviewer);
        }

        return CashSessionResponse.From(view, await users.GetDisplayNamesAsync(people, cancellationToken));
    }
}
