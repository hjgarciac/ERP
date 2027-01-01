using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Domain;
using FluentValidation;

namespace Erp.Modules.Organization.Endpoints;

/// <summary>Serie de numeración.</summary>
/// <param name="Prefix">Vacío si los números van sin prefijo.</param>
/// <param name="RangeTo">Último número, incluido; <c>null</c> = sin fin.</param>
/// <param name="ValidTo">Último día, incluido; <c>null</c> = no vence.</param>
/// <param name="AlertPercent">Avisa al consumir este porcentaje del rango.</param>
/// <param name="AlertDays">Avisa cuando falten estos días para vencer.</param>
/// <param name="NumberPeriod"><c>year</c> o <c>year_month</c>: se escribe entre el prefijo y el consecutivo; <c>null</c> = nada.</param>
/// <param name="NumberDigits">Cifras del consecutivo, con ceros a la izquierda; <c>null</c> = sin ceros.</param>
/// <param name="InUse">Ya numeró: solo cambian el final del rango y de la vigencia, los avisos y el estado.</param>
/// <param name="Remaining">Números que quedan; <c>null</c> = sin fin.</param>
/// <param name="Alerts"><c>expired</c>, <c>expiring</c>, <c>exhausted</c> o <c>running_out</c>, hoy en la sucursal.</param>
/// <param name="Version">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record NumberingSeriesResponse(
    Guid Id,
    Guid CompanyId,
    Guid BranchId,
    string DocumentType,
    string Code,
    string Prefix,
    long RangeFrom,
    long? RangeTo,
    long NextNumber,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool IsFiscal,
    int? AlertPercent,
    int? AlertDays,
    bool IsActive,
    bool InUse,
    long? Remaining,
    IReadOnlyList<string> Alerts,
    int Version,
    string? NumberPeriod = null,
    int? NumberDigits = null)
{
    internal static NumberingSeriesResponse From(SeriesStatus status)
    {
        var s = status.Series;
        return new NumberingSeriesResponse(
            s.Id, s.CompanyId, s.BranchId, s.DocumentType, s.Code, s.Prefix, s.RangeFrom, s.RangeTo, s.NextNumber, s.ValidFrom, s.ValidTo,
            s.IsFiscal, s.AlertPercent, s.AlertDays, s.IsActive, s.LastIssuedAt is not null, s.Remaining, status.Alerts, s.Version,
            NumberPeriods.NameOf(s.NumberPeriod), s.NumberDigits);
    }
}

/// <summary>Series que hay que renovar o ampliar.</summary>
public sealed record NumberingAlertsResponse(IReadOnlyList<NumberingSeriesResponse> Items);

/// <summary>Cómo queda una serie.</summary>
/// <param name="BranchId">Solo al crearla: después no cambia.</param>
/// <param name="NextNumber"><c>null</c> = el primero del rango o, si ya numeró, el que tiene.</param>
/// <param name="Version"><c>null</c> solo al crearla.</param>
/// <param name="NumberPeriod"><c>year</c> o <c>year_month</c>; <c>null</c> = no se escribe.</param>
/// <param name="NumberDigits">Cifras del consecutivo, con ceros a la izquierda; <c>null</c> = sin ceros.</param>
public sealed record SaveNumberingSeriesRequest(
    Guid? BranchId,
    string? DocumentType,
    string? Code,
    string? Prefix,
    long? RangeFrom,
    long? RangeTo,
    long? NextNumber,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    bool? IsFiscal,
    int? AlertPercent,
    int? AlertDays,
    bool? IsActive,
    int? Version,
    string? NumberPeriod = null,
    int? NumberDigits = null)
{
    internal SeriesDetails ToDetails() => new(
        DocumentType!, Code, Prefix, RangeFrom!.Value, RangeTo, NextNumber, ValidFrom!.Value, ValidTo, IsFiscal!.Value, AlertPercent,
        AlertDays, IsActive!.Value, NumberPeriods.Read(NumberPeriod), NumberDigits);
}

internal static class NumberPeriods
{
    public static string? NameOf(NumberPeriod? period) => period switch
    {
        NumberPeriod.Year => "year",
        NumberPeriod.YearMonth => "year_month",
        _ => null,
    };

    public static NumberPeriod? Read(string? name) => name switch
    {
        "year" => NumberPeriod.Year,
        "year_month" => NumberPeriod.YearMonth,
        _ => null,
    };
}

internal sealed class SaveNumberingSeriesRequestValidator : AbstractValidator<SaveNumberingSeriesRequest>
{
    public SaveNumberingSeriesRequestValidator()
    {
        RuleFor(r => r.DocumentType).NotEmpty();
        RuleFor(r => r.Code).NotEmpty().MaximumLength(StructureRules.CodeMaxLength);
        RuleFor(r => r.Prefix).MaximumLength(NumberingSeries.PrefixMaxLength);
        RuleFor(r => r.RangeFrom).NotNull();
        RuleFor(r => r.ValidFrom).NotNull();
        RuleFor(r => r.IsFiscal).NotNull();
        RuleFor(r => r.IsActive).NotNull();
        RuleFor(r => r.NumberPeriod).Must(p => p is null || NumberPeriods.Read(p) is not null);
        RuleFor(r => r.NumberDigits).InclusiveBetween(1, NumberFormat.MaxDigits);
    }
}
