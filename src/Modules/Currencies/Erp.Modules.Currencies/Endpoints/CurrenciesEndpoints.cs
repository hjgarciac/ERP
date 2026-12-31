using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Validation;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Erp.Modules.Currencies.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Currencies.Endpoints;

internal static class CurrenciesEndpoints
{
    public const string Route = "/api/v1/currencies";
    public const string RateTypesRoute = Route + "/rate-types";
    public const string RatesRoute = Route + "/rates";
    public const string ConversionRoute = Route + "/conversion";

    /// <summary>Último instante de un día, con la precisión de las tasas.</summary>
    private static readonly TimeOnly EndOfDay = new(23, 59, 59);

    public static IEndpointRouteBuilder MapCurrenciesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var settings = endpoints.MapGroup(Route).WithTags("Currencies");
        settings.MapGet("/", ListCurrenciesAsync).RequirePermission(CurrenciesPermissions.SettingsRead).WithName("ListCurrencies");
        settings.MapPut("/{code}", SaveCurrencyAsync)
            .RequirePermission(CurrenciesPermissions.SettingsManage)
            .RequireIdempotency<SaveCurrencyRequest>()
            .WithValidation<SaveCurrencyRequest>()
            .WithName("SaveCurrency");
        settings.MapGet("/rate-types", ListRateTypesAsync).RequirePermission(CurrenciesPermissions.RatesRead).WithName("ListRateTypes");
        settings.MapPut("/rate-types/{code}", SaveRateTypeAsync)
            .RequirePermission(CurrenciesPermissions.SettingsManage)
            .RequireIdempotency<SaveRateTypeRequest>()
            .WithValidation<SaveRateTypeRequest>()
            .WithName("SaveRateType");
        settings.MapPost("/conversion", ConvertAsync)
            .RequirePermission(CurrenciesPermissions.RatesRead)
            .AllowWithoutIdempotency("Solo calcula: no guarda nada.")
            .WithValidation<ConvertRequest>()
            .WithName("ConvertCurrency");
        MapRates(endpoints.MapGroup(RatesRoute).WithTags("Exchange rates"));
        return endpoints;
    }

    private static void MapRates(RouteGroupBuilder rates)
    {
        rates.MapGet("/", ListRatesAsync).RequirePermission(CurrenciesPermissions.RatesRead).WithName("ListExchangeRates");
        rates.MapPost("/", RegisterRateAsync)
            .RequirePermission(CurrenciesPermissions.RatesManage)
            .RequireIdempotency<RegisterRateRequest>()
            .WithValidation<RegisterRateRequest>()
            .WithName("RegisterExchangeRate");
        rates.MapPost("/import", ImportRatesAsync)
            .RequirePermission(CurrenciesPermissions.RatesManage)
            .RequireIdempotency<ImportRatesRequest>()
            .WithValidation<ImportRatesRequest>()
            .WithName("ImportExchangeRates");
        rates.MapGet("/{rateId:guid}/history", GetHistoryAsync)
            .RequirePermission(CurrenciesPermissions.RatesRead).WithName("GetExchangeRateHistory");
        rates.MapGet("/{rateId:guid}/documents", ListDocumentsAsync)
            .RequirePermission(CurrenciesPermissions.RatesRead).WithName("ListExchangeRateDocuments");
        rates.MapPost("/{rateId:guid}/correction", CorrectRateAsync)
            .RequirePermission(CurrenciesPermissions.RatesManage)
            .RequireIdempotency<CorrectRateRequest>()
            .WithValidation<CorrectRateRequest>()
            .WithName("CorrectExchangeRate");
        rates.MapPost("/{rateId:guid}/annulment", AnnulRateAsync)
            .RequirePermission(CurrenciesPermissions.RatesManage)
            .RequireIdempotency<AnnulRateRequest>()
            .WithValidation<AnnulRateRequest>()
            .WithName("AnnulExchangeRate");
    }

    private static async Task<Ok<CurrencyListResponse>> ListCurrenciesAsync(
        ICurrencySettingsRepository repository, CancellationToken cancellationToken) =>
        TypedResults.Ok(new CurrencyListResponse(
            [.. (await repository.ListCurrenciesAsync(cancellationToken)).Select(c => CurrencyResponse.From(c, repository.GetRowVersion(c)))],
            [.. IsoCurrencies.All.Select(c => new IsoCurrencyResponse(c.Code, c.DecimalPlaces))]));

    private static async Task<Results<Ok<CurrencyResponse>, ProblemHttpResult>> SaveCurrencyAsync(
        string code, SaveCurrencyRequest request, CurrencySettings settings, ICurrencySettingsRepository repository,
        CancellationToken cancellationToken)
    {
        var result = await settings.SaveCurrencyAsync(
            code, request.DecimalPlaces, CurrencyNames.ReadRounding(request.Rounding!), request.IsActive!.Value, request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(CurrencyResponse.From(result.Value, repository.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<RateTypeListResponse>> ListRateTypesAsync(
        CurrencySettings settings, ICurrencySettingsRepository repository, CancellationToken cancellationToken) =>
        TypedResults.Ok(new RateTypeListResponse(
            [.. (await settings.ListRateTypesAsync(cancellationToken)).Select(RateTypeResponse.From)],
            await settings.ListProvidersAsync(cancellationToken),
            [.. (await repository.ListCurrenciesAsync(cancellationToken)).Where(c => c.IsActive).Select(c => c.Code)]));

    private static async Task<Results<Ok<RateTypeResponse>, ProblemHttpResult>> SaveRateTypeAsync(
        string code, SaveRateTypeRequest request, CurrencySettings settings, CancellationToken cancellationToken)
    {
        var provider = string.IsNullOrEmpty(request.ProviderCode) ? null : request.ProviderCode;
        var result = await settings.SaveRateTypeAsync(code, request.Name, provider, request.RowVersion, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(RateTypeResponse.From(result.Value)) : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<ConversionResponse>, ProblemHttpResult>> ConvertAsync(
        ConvertRequest request, ICurrencyConverter converter, CancellationToken cancellationToken)
    {
        var result = await converter.ConvertAsync(
            new ConversionRequest(
                request.Amount!.Value, request.From!, request.To!, request.Date!.Value, request.Time ?? EndOfDay, request.RateType!),
            cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(ConversionResponse.From(result.Value)) : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<CursorPage<ExchangeRateResponse>>> ListRatesAsync(
        [AsParameters] RateFilter filter, [AsParameters] PageRequest page, CurrenciesQueries queries, RateResponses responses,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await responses.CreateAsync(await queries.ListAsync(filter, page, cancellationToken), cancellationToken));

    private static async Task<Results<Created<ExchangeRateResponse>, ProblemHttpResult>> RegisterRateAsync(
        RegisterRateRequest request, ExchangeRateAdministration administration, CurrenciesQueries queries, RateResponses responses,
        CancellationToken cancellationToken)
    {
        var slot = new RateSlot(
            request.From!, request.To!, request.RateType!, request.ValueDate!.Value, request.ValueTime ?? TimeOnly.MinValue);
        var result = await administration.RegisterAsync(slot, request.Rate!.Value, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{RatesRoute}/{result.Value.Id}/history", await responses.CreateAsync(queries.Saved(result.Value), cancellationToken))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<ImportRatesResponse>> ImportRatesAsync(
        ImportRatesRequest request, RateImport import, CancellationToken cancellationToken)
    {
        var dryRun = request.DryRun!.Value;
        var result = await import.RunAsync(request.Content!, request.DecimalSeparator![0], dryRun, cancellationToken);
        return TypedResults.Ok(new ImportRatesResponse(
            !dryRun && result.Errors.Count == 0, result.Created, result.Unchanged, [.. result.Errors.Select(ImportErrorResponse.From)]));
    }

    private static async Task<Results<Ok<ExchangeRateHistoryResponse>, ProblemHttpResult>> GetHistoryAsync(
        Guid rateId, CurrenciesQueries queries, RateResponses responses, CancellationToken cancellationToken)
    {
        var history = await queries.ListHistoryAsync(rateId, cancellationToken);
        return history.Count == 0
            ? CurrencyErrors.RateNotFound.ToTypedProblem()
            : TypedResults.Ok(new ExchangeRateHistoryResponse(await responses.CreateAsync(history, cancellationToken)));
    }

    private static async Task<Results<Ok<CursorPage<RateDocument>>, ProblemHttpResult>> ListDocumentsAsync(
        Guid rateId, [AsParameters] PageRequest page, IExchangeRateRepository rates, IExchangeRateUsage usage,
        CancellationToken cancellationToken) =>
        await rates.FindAsync(rateId, cancellationToken) is null
            ? CurrencyErrors.RateNotFound.ToTypedProblem()
            : TypedResults.Ok(await usage.ListIssuedDocumentsAsync(rateId, page, cancellationToken));

    private static async Task<Results<Ok<ExchangeRateResponse>, ProblemHttpResult>> CorrectRateAsync(
        Guid rateId, CorrectRateRequest request, ExchangeRateAdministration administration, CurrenciesQueries queries,
        RateResponses responses, CancellationToken cancellationToken) =>
        await ReplacedAsync(
            await administration.CorrectAsync(rateId, request.Rate!.Value, request.Reason, cancellationToken), queries, responses, cancellationToken);

    private static async Task<Results<Ok<ExchangeRateResponse>, ProblemHttpResult>> AnnulRateAsync(
        Guid rateId, AnnulRateRequest request, ExchangeRateAdministration administration, CurrenciesQueries queries,
        RateResponses responses, CancellationToken cancellationToken) =>
        await ReplacedAsync(
            await administration.AnnulAsync(rateId, request.Reason, cancellationToken), queries, responses, cancellationToken);

    private static async Task<Results<Ok<ExchangeRateResponse>, ProblemHttpResult>> ReplacedAsync(
        Result<ExchangeRate> result, CurrenciesQueries queries, RateResponses responses, CancellationToken cancellationToken) =>
        result.IsSuccess
            ? TypedResults.Ok(await responses.CreateAsync(queries.Saved(result.Value), cancellationToken))
            : result.Error.ToTypedProblem();
}
