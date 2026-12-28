using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Sales.Application;
using Erp.Modules.Sales.Domain;
using Erp.Modules.Sales.Infrastructure;
using Erp.SharedKernel.Results;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Sales.Endpoints;

/// <summary>Porcentajes de comisión de una empresa: el general y los de cada vendedor (ADR-0037).</summary>
internal static class CommissionEndpoints
{
    private const string CompanyParameter = "companyId";

    public static void MapCommissionEndpoints(this RouteGroupBuilder sales)
    {
        var rates = sales.MapGroup("/companies/{companyId:guid}/commission-rates");
        rates.MapGet("/", ListAsync)
            .RequirePermission(SalesPermissions.CommissionRead, DataScopeKind.Company, CompanyParameter).WithName("ListCommissionRates");
        rates.MapPost("/", RegisterAsync)
            .Manages<RegisterCommissionRateRequest>().WithValidation<RegisterCommissionRateRequest>().WithName("RegisterCommissionRate");
        rates.MapPut("/{rateId:guid}", EndAsync)
            .Manages<EndCommissionRateRequest>().WithValidation<EndCommissionRateRequest>().WithName("EndCommissionRate");
        rates.MapDelete("/{rateId:guid}", VoidAsync).Manages<NoBody>().WithName("VoidCommissionRate");
    }

    private static RouteHandlerBuilder Manages<TRequest>(this RouteHandlerBuilder endpoint)
        where TRequest : class =>
        endpoint.RequirePermission(SalesPermissions.CommissionManage, DataScopeKind.Company, CompanyParameter).RequireIdempotency<TRequest>();

    /// <summary>Porcentajes registrados, del más reciente al más antiguo.</summary>
    /// <param name="salespersonId">Solo los de ese vendedor; sin él, también los generales.</param>
    /// <param name="endsFrom">Solo los que rigen ese día o después; sin ella, todo el historial.</param>
    private static async Task<Ok<CursorPage<CommissionRateResponse>>> ListAsync(
        Guid companyId, Guid? salespersonId, DateOnly? endsFrom, [AsParameters] PageRequest page, CommissionQueries queries, IPartiesApi parties,
        CancellationToken cancellationToken)
    {
        var found = await queries.ListRatesAsync(new CommissionRateFilter(companyId, salespersonId, endsFrom), page, cancellationToken);
        var people = found.Items.Select(r => r.Rate.SalespersonId).OfType<Guid>().Distinct().ToList();
        var names = people.Count == 0 ? new Dictionary<Guid, PartyName>() : await parties.GetNamesAsync(people, cancellationToken);
        return TypedResults.Ok(found.Map(r => CommissionRateResponse.From(
            r.Rate, r.Version, r.Rate.SalespersonId is { } id ? names.GetValueOrDefault(id)?.DisplayName : null)));
    }

    private static async Task<Results<Ok<CommissionRateResponse>, ProblemHttpResult>> RegisterAsync(
        Guid companyId, RegisterCommissionRateRequest request, CommissionRates rates, ICommissionRateStore store, IPartiesApi parties,
        CancellationToken cancellationToken) =>
        await RespondAsync(
            await rates.RegisterAsync(
                new CommissionRateData(companyId, request.SalespersonId, request.Percent!.Value, request.ValidFrom!.Value, request.ValidTo),
                cancellationToken),
            store,
            parties,
            cancellationToken);

    /// <summary>Cambia hasta cuándo rige un porcentaje.</summary>
    private static async Task<Results<Ok<CommissionRateResponse>, ProblemHttpResult>> EndAsync(
        Guid companyId, Guid rateId, EndCommissionRateRequest request, CommissionRates rates, ICommissionRateStore store, IPartiesApi parties,
        CancellationToken cancellationToken) =>
        await RespondAsync(
            await rates.EndAsync(companyId, rateId, request.ValidTo, request.RowVersion, cancellationToken), store, parties, cancellationToken);

    private static async Task<Results<NoContent, ProblemHttpResult>> VoidAsync(
        Guid companyId, Guid rateId, CommissionRates rates, CancellationToken cancellationToken)
    {
        var voided = await rates.VoidAsync(companyId, rateId, cancellationToken);
        return voided.IsSuccess ? TypedResults.NoContent() : voided.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CommissionRateResponse>, ProblemHttpResult>> RespondAsync(
        Result<CommissionRate> result, ICommissionRateStore store, IPartiesApi parties, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return result.Error.ToTypedProblem();
        }

        var rate = result.Value;
        var name = rate.SalespersonId is { } id ? (await parties.GetNamesAsync([id], cancellationToken)).GetValueOrDefault(id)?.DisplayName : null;
        return TypedResults.Ok(CommissionRateResponse.From(rate, store.VersionOf(rate), name));
    }
}

/// <summary>Un porcentaje de comisión con su vigencia.</summary>
/// <param name="SalespersonId"><c>null</c> = el general de la empresa.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
/// <param name="IsVoided">Se registró por error: no rige en ninguna fecha.</param>
public sealed record CommissionRateResponse(
    Guid Id, Guid? SalespersonId, string? SalespersonName, decimal Percent, DateOnly ValidFrom, DateOnly? ValidTo, bool IsVoided, uint RowVersion)
{
    internal static CommissionRateResponse From(CommissionRate rate, uint version, string? salesperson) =>
        new(rate.Id, rate.SalespersonId, salesperson, rate.Percent, rate.ValidFrom, rate.ValidTo, rate.IsVoided, version);
}

/// <summary>Registra un porcentaje; si el anterior no tenía fin, termina el día antes.</summary>
/// <param name="SalespersonId"><c>null</c> = el general, para los vendedores que no tengan uno propio.</param>
/// <param name="Percent">De 0 a 100. Con 0, el vendedor no comisiona aunque haya uno general.</param>
/// <param name="ValidFrom">Hoy o después.</param>
/// <param name="ValidTo">Último día; <c>null</c> = sin fin.</param>
public sealed record RegisterCommissionRateRequest(Guid? SalespersonId, decimal? Percent, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>Cambia el último día de un porcentaje.</summary>
/// <param name="ValidTo"><c>null</c> = vuelve a no tener fin.</param>
public sealed record EndCommissionRateRequest(DateOnly? ValidTo, uint? RowVersion);

internal sealed class RegisterCommissionRateRequestValidator : AbstractValidator<RegisterCommissionRateRequest>
{
    public RegisterCommissionRateRequestValidator()
    {
        RuleFor(r => r.Percent).NotNull();
        RuleFor(r => r.ValidFrom).NotNull();
    }
}

/// <summary>Sin reglas de campo: las fechas las comprueba el dominio.</summary>
internal sealed class EndCommissionRateRequestValidator : AbstractValidator<EndCommissionRateRequest>;
