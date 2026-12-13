using System.Text.Json.Serialization;
using Erp.BuildingBlocks.Pagination;
using Erp.Modules.Currencies.Application;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Currencies.Domain;
using Erp.Modules.Currencies.Infrastructure;
using Erp.Modules.Identity.Contracts.Users;
using Erp.SharedKernel.Results;
using FluentValidation;

namespace Erp.Modules.Currencies.Endpoints;

/// <summary>Monedas configuradas y las que se pueden habilitar.</summary>
/// <param name="Items">Monedas que el tenant ha configurado.</param>
/// <param name="Catalog">Todas las de ISO 4217, con sus decimales.</param>
public sealed record CurrencyListResponse(IReadOnlyList<CurrencyResponse> Items, IReadOnlyList<IsoCurrencyResponse> Catalog);

public sealed record IsoCurrencyResponse(string Code, int DecimalPlaces);

/// <summary>Moneda configurada.</summary>
/// <param name="Rounding"><c>half_up</c>, <c>half_even</c> o <c>down</c>.</param>
/// <param name="RowVersion">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record CurrencyResponse(string Code, int DecimalPlaces, string Rounding, bool IsActive, uint RowVersion)
{
    internal static CurrencyResponse From(EnabledCurrency currency, uint rowVersion) =>
        new(currency.Code, currency.DecimalPlaces, CurrencyNames.Of(currency.Rounding), currency.IsActive, rowVersion);
}

/// <summary>Cómo queda configurada una moneda.</summary>
/// <param name="DecimalPlaces"><c>null</c> = los que ya tenía o, si es nueva, los de ISO 4217.</param>
/// <param name="RowVersion"><c>null</c> solo la primera vez.</param>
public sealed record SaveCurrencyRequest(int? DecimalPlaces, string? Rounding, bool? IsActive, uint? RowVersion);

/// <summary>Tipos de tasa y lo necesario para elegir fuente y monedas.</summary>
/// <param name="Providers">Códigos de las fuentes automáticas disponibles.</param>
/// <param name="Currencies">Monedas habilitadas: entre ellas se registran las tasas.</param>
public sealed record RateTypeListResponse(
    IReadOnlyList<RateTypeResponse> Items, IReadOnlyList<string> Providers, IReadOnlyList<string> Currencies);

/// <summary>Tipo de tasa.</summary>
/// <param name="Name"><c>null</c> en los comunes, cuyo nombre se traduce.</param>
/// <param name="ProviderCode">Fuente automática; <c>null</c> = solo carga manual.</param>
/// <param name="RowVersion"><c>null</c> si aún no se configuró.</param>
public sealed record RateTypeResponse(string Code, string? Name, string? ProviderCode, uint? RowVersion)
{
    internal static RateTypeResponse From(RateTypeView type) => new(type.Code, type.Name, type.ProviderCode, type.RowVersion);
}

public sealed record SaveRateTypeRequest(string? Name, string? ProviderCode, uint? RowVersion);

/// <summary>Una unidad de <paramref name="From"/> vale <paramref name="Rate"/> de <paramref name="To"/>.</summary>
/// <param name="ValueTime">Hora local desde la que rige ese día.</param>
/// <param name="Rate">Viaja como texto: un navegador redondearía el número.</param>
/// <param name="Source"><c>manual</c> o <c>automatic</c>.</param>
/// <param name="Status"><c>current</c>, <c>replaced</c> o <c>void</c> (a esa fecha y hora ya no hay tasa).</param>
/// <param name="Reason">Motivo de la corrección o anulación.</param>
/// <param name="CreatedBy">Nombre de quien la registró, si sigue registrado; <c>null</c> en las automáticas.</param>
public sealed record ExchangeRateResponse(
    Guid Id,
    string From,
    string To,
    string RateType,
    DateOnly ValueDate,
    TimeOnly ValueTime,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Rate,
    string Source,
    string? ProviderCode,
    string Status,
    string? Reason,
    DateTimeOffset CreatedAt,
    string? CreatedBy);

public sealed record ExchangeRateHistoryResponse(IReadOnlyList<ExchangeRateResponse> Items);

/// <summary>Tasa que se registra a mano.</summary>
/// <param name="ValueTime"><c>null</c> = desde las 00:00.</param>
public sealed record RegisterRateRequest(
    string? From, string? To, string? RateType, DateOnly? ValueDate, TimeOnly? ValueTime, decimal? Rate);

public sealed record CorrectRateRequest(decimal? Rate, string? Reason);

public sealed record AnnulRateRequest(string? Reason);

/// <summary>Importe que se quiere convertir.</summary>
/// <param name="Date">Fecha del documento, en la zona horaria de la sucursal.</param>
/// <param name="Time">Hora en la misma zona; <c>null</c> = al final del día.</param>
public sealed record ConvertRequest(decimal? Amount, string? From, string? To, DateOnly? Date, TimeOnly? Time, string? RateType);

/// <summary>Importe convertido y la tasa usada.</summary>
/// <param name="ExactAmount">Sin redondear.</param>
/// <param name="Amount">Redondeado con la política de la moneda de destino.</param>
/// <param name="Rate"><c>null</c> si las dos monedas son la misma.</param>
public sealed record ConversionResponse(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal ExactAmount,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Amount,
    string Currency,
    AppliedRateResponse? Rate)
{
    internal static ConversionResponse From(CurrencyConversion conversion) => new(
        conversion.ExactAmount,
        conversion.Amount.Amount,
        conversion.Amount.Currency.Code,
        conversion.Rate is { } rate
            ? new AppliedRateResponse(rate.Id, rate.From, rate.To, rate.ValueDate, rate.ValueTime, rate.Rate, rate.Inverted, rate.IsStale, rate.AgeInDays)
            : null);
}

/// <summary>Tasa con la que se convirtió.</summary>
/// <param name="Inverted">Se dividió por la tasa, registrada en el sentido contrario.</param>
/// <param name="IsStale">No había tasa del día y se usó la última anterior.</param>
public sealed record AppliedRateResponse(
    Guid Id,
    string From,
    string To,
    DateOnly ValueDate,
    TimeOnly ValueTime,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)] decimal Rate,
    bool Inverted,
    bool IsStale,
    int AgeInDays);

/// <summary>Archivo de tasas que se comprueba o se guarda.</summary>
/// <param name="Content">Texto del CSV, con las columnas from, to, type, date, time y rate.</param>
/// <param name="DecimalSeparator">«.» o «,».</param>
/// <param name="DryRun">Solo comprueba el archivo.</param>
public sealed record ImportRatesRequest(string? Content, string? DecimalSeparator, bool? DryRun);

/// <summary>Resultado de comprobar o guardar un archivo.</summary>
/// <param name="Saved">Con algún error, o si solo se comprobaba, no se guarda nada.</param>
/// <param name="Unchanged">Ya estaban registradas con el mismo valor.</param>
public sealed record ImportRatesResponse(bool Saved, int Created, int Unchanged, IReadOnlyList<ImportErrorResponse> Errors);

/// <summary>Error en una línea del archivo.</summary>
/// <param name="Line">Línea del archivo; la 1 son los títulos.</param>
/// <param name="Code">Código de error estable.</param>
/// <param name="Args">Valores del mensaje.</param>
public sealed record ImportErrorResponse(int Line, string Code, string Message, IReadOnlyDictionary<string, object?>? Args)
{
    internal static ImportErrorResponse From(ImportError error) =>
        new(error.Line, error.Error.Code, error.Error.Message, error.Error.Args);
}

/// <summary>Completa las tasas con el nombre de quien las registró.</summary>
internal sealed class RateResponses(IIdentityUsersApi users)
{
    public async Task<ExchangeRateResponse> CreateAsync(RateRecord record, CancellationToken cancellationToken) =>
        (await CreateAsync([record], cancellationToken))[0];

    public async Task<CursorPage<ExchangeRateResponse>> CreateAsync(CursorPage<RateRecord> page, CancellationToken cancellationToken) =>
        new(await CreateAsync(page.Items, cancellationToken), page.NextCursor);

    public async Task<IReadOnlyList<ExchangeRateResponse>> CreateAsync(IReadOnlyList<RateRecord> records, CancellationToken cancellationToken)
    {
        var ids = records.Where(r => r.Rate.Source == RateSource.Manual).Select(r => r.CreatedBy).Distinct().ToList();
        var names = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await users.GetDisplayNamesAsync(ids, cancellationToken);
        return [.. records.Select(r => new ExchangeRateResponse(
            r.Rate.Id, r.Rate.FromCurrency, r.Rate.ToCurrency, r.Rate.RateType, r.Rate.ValueDate, r.Rate.ValueTime, r.Rate.Rate,
            CurrencyNames.Of(r.Rate.Source), r.Rate.ProviderCode, Status(r), r.Rate.Reason, r.CreatedAt,
            r.Rate.Source == RateSource.Manual ? names.GetValueOrDefault(r.CreatedBy) : null))];
    }

    private static string Status(RateRecord record) => record switch
    {
        { Rate.IsVoid: true } => "void",
        { IsCurrent: true } => "current",
        _ => "replaced",
    };
}

internal sealed class SaveCurrencyRequestValidator : AbstractValidator<SaveCurrencyRequest>
{
    public SaveCurrencyRequestValidator()
    {
        RuleFor(r => r.Rounding).NotEmpty().Must(r => string.IsNullOrEmpty(r) || CurrencyNames.ToRounding(r) is not null);
        RuleFor(r => r.IsActive).NotNull();
    }
}

internal sealed class SaveRateTypeRequestValidator : AbstractValidator<SaveRateTypeRequest>
{
    public SaveRateTypeRequestValidator() => RuleFor(r => r.Name).MaximumLength(RateType.NameMaxLength);
}

internal sealed class RegisterRateRequestValidator : AbstractValidator<RegisterRateRequest>
{
    public RegisterRateRequestValidator()
    {
        RuleFor(r => r.From).NotEmpty();
        RuleFor(r => r.To).NotEmpty();
        RuleFor(r => r.RateType).NotEmpty();
        RuleFor(r => r.ValueDate).NotNull();
        RuleFor(r => r.Rate).NotNull();
    }
}

internal sealed class CorrectRateRequestValidator : AbstractValidator<CorrectRateRequest>
{
    public CorrectRateRequestValidator()
    {
        RuleFor(r => r.Rate).NotNull();
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(ExchangeRate.ReasonMaxLength);
    }
}

internal sealed class AnnulRateRequestValidator : AbstractValidator<AnnulRateRequest>
{
    public AnnulRateRequestValidator() => RuleFor(r => r.Reason).NotEmpty().MaximumLength(ExchangeRate.ReasonMaxLength);
}

internal sealed class ConvertRequestValidator : AbstractValidator<ConvertRequest>
{
    public ConvertRequestValidator()
    {
        RuleFor(r => r.Amount).NotNull();
        RuleFor(r => r.From).NotEmpty();
        RuleFor(r => r.To).NotEmpty();
        RuleFor(r => r.Date).NotNull();
        RuleFor(r => r.RateType).NotEmpty();
    }
}

internal sealed class ImportRatesRequestValidator : AbstractValidator<ImportRatesRequest>
{
    private const int MaxLength = 1_000_000;

    public ImportRatesRequestValidator()
    {
        RuleFor(r => r.Content).NotEmpty().MaximumLength(MaxLength);
        RuleFor(r => r.DecimalSeparator).NotNull().Must(s => s is null or "." or ",");
        RuleFor(r => r.DryRun).NotNull();
    }
}
