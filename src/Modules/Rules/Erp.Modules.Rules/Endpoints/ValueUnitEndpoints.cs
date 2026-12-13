using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Modules.Rules.Infrastructure;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Rules.Endpoints;

/// <summary>Unidades con las que se expresan umbrales en las condiciones, y su valor en cada periodo.</summary>
internal static class ValueUnitEndpoints
{
    public const string Route = RulesEndpoints.RoutePrefix + "/value-units";

    public static IEndpointRouteBuilder MapValueUnitEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var units = endpoints.MapGroup(Route).WithTags("Value units");
        units.MapGet("/", ListAsync).RequirePermission(RulesPermissions.SetsRead).WithName("ListValueUnits");
        units.MapPost("/", CreateAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<CreateValueUnitRequest>()
            .WithValidation<CreateValueUnitRequest>()
            .WithName("CreateValueUnit");
        units.MapPut("/{unitId:guid}", ChangeAsync)
            .RequirePermission(RulesPermissions.SetsManage)
            .RequireIdempotency<ChangeValueUnitRequest>()
            .WithValidation<ChangeValueUnitRequest>()
            .WithName("ChangeValueUnit");
        units.MapDelete("/{unitId:guid}", RemoveAsync)
            .RequirePermission(RulesPermissions.SetsManage).RequireIdempotency<NoBody>().WithName("RemoveValueUnit");
        return endpoints;
    }

    private static async Task<Ok<CursorPage<ValueUnitResponse>>> ListAsync(
        string? search, [AsParameters] PageRequest page, RulesQueries queries, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListUnitsAsync(search, page, cancellationToken)).Map(u => ValueUnitResponse.From(u.Unit, u.RowVersion)));

    private static async Task<Results<Created<ValueUnitResponse>, ProblemHttpResult>> CreateAsync(
        CreateValueUnitRequest request, ValueUnitAdministration administration, IValueUnitRepository units, CancellationToken cancellationToken)
    {
        var result = await administration.CreateAsync(
            request.Code!, request.ValidFrom!.Value, request.ValidTo, request.Value!.Value, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{Route}/{result.Value.Id}", ValueUnitResponse.From(result.Value, units.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ValueUnitResponse>, ProblemHttpResult>> ChangeAsync(
        Guid unitId, ChangeValueUnitRequest request, ValueUnitAdministration administration, IValueUnitRepository units,
        CancellationToken cancellationToken)
    {
        var result = await administration.ChangeAsync(
            unitId, request.ValidFrom!.Value, request.ValidTo, request.Value!.Value, request.RowVersion!.Value, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(ValueUnitResponse.From(result.Value, units.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveAsync(
        Guid unitId, uint rowVersion, ValueUnitAdministration administration, CancellationToken cancellationToken)
    {
        var result = await administration.RemoveAsync(unitId, rowVersion, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }
}

/// <summary>Valor de una unidad en un periodo, con ambos extremos incluidos.</summary>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="Value">Viaja como texto: un navegador redondearía el número.</param>
/// <param name="RowVersion">Se devuelve al editar, para detectar cambios simultáneos.</param>
public sealed record ValueUnitResponse(
    Guid Id,
    string Code,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Value,
    uint RowVersion)
{
    internal static ValueUnitResponse From(ValueUnitValue unit, uint rowVersion) =>
        new(unit.Id, unit.Code, unit.ValidFrom, unit.ValidTo, unit.Value, rowVersion);
}

public sealed record CreateValueUnitRequest(string? Code, DateOnly? ValidFrom, DateOnly? ValidTo, decimal? Value);

public sealed record ChangeValueUnitRequest(DateOnly? ValidFrom, DateOnly? ValidTo, decimal? Value, uint? RowVersion);

internal sealed class CreateValueUnitRequestValidator : AbstractValidator<CreateValueUnitRequest>
{
    public CreateValueUnitRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(ValueUnitValue.CodeMaxLength);
        RuleFor(r => r.ValidFrom).NotNull();
        RuleFor(r => r.Value).NotNull();
    }
}

internal sealed class ChangeValueUnitRequestValidator : AbstractValidator<ChangeValueUnitRequest>
{
    public ChangeValueUnitRequestValidator()
    {
        RuleFor(r => r.ValidFrom).NotNull();
        RuleFor(r => r.Value).NotNull();
        RuleFor(r => r.RowVersion).NotNull();
    }
}
