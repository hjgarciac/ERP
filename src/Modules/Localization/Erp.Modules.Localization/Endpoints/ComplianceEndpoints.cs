using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Translations;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>Calendario fiscal y reportes legales de una empresa, según su paquete de país. Son consultas: no cambian nada.</summary>
internal static class ComplianceEndpoints
{
    public const string RoutePrefix = "/api/v1/localization/companies/{companyId:guid}";

    private const string CompanyParameter = "companyId";
    private const int MaxDays = 366;
    private const int DefaultDays = 90;

    public static IEndpointRouteBuilder MapComplianceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var company = endpoints.MapGroup(RoutePrefix).WithTags("Compliance");
        company.MapGet("/fiscal-calendar", GetCalendarAsync)
            .RequirePermission(FiscalPermissions.CalendarRead, DataScopeKind.Company, CompanyParameter).WithName("GetFiscalCalendar");
        company.MapGet("/legal-reports", ListReportsAsync)
            .RequirePermission(FiscalPermissions.ReportExport, DataScopeKind.Company, CompanyParameter).WithName("ListLegalReports");
        company.MapGet("/legal-reports/{code}/file", DownloadReportAsync)
            .RequirePermission(FiscalPermissions.ReportExport, DataScopeKind.Company, CompanyParameter).WithName("DownloadLegalReport");
        return endpoints;
    }

    /// <summary>Sin fechas, los próximos 90 días. No se pagina: un año de vencimientos son unas decenas.</summary>
    private static async Task<Results<Ok<FiscalCalendarResponse>, ProblemHttpResult>> GetCalendarAsync(
        Guid companyId, DateOnly? from, DateOnly? to, ILocalizationExtensions extensions, FiscalCalendars calendars, HttpRequest request,
        TranslationCatalog translations, CancellationToken cancellationToken)
    {
        if (await extensions.FindCompanyAsync(companyId, cancellationToken) is not { } company)
        {
            return FiscalErrors.CompanyNotFound.ToTypedProblem();
        }

        var today = await calendars.TodayAsync(company, cancellationToken);
        var first = from ?? today;
        var last = to ?? DateOnly.FromDayNumber(Math.Min(first.DayNumber + DefaultDays, DateOnly.MaxValue.DayNumber));
        if (first > last)
        {
            return ComplianceErrors.PeriodInvalid.ToTypedProblem();
        }

        if (last.DayNumber - first.DayNumber >= MaxDays)
        {
            return ComplianceErrors.PeriodTooLong.ToTypedProblem();
        }

        var texts = new FiscalTexts(request, translations);
        return TypedResults.Ok(new FiscalCalendarResponse(
            today,
            [
                .. calendars.List(company, today, first, last).Select(d => new FiscalDeadlineResponse(
                    d.Deadline.Code, texts.Obligation(d.Deadline.Code), d.Deadline.PeriodStart, d.Deadline.PeriodEnd, d.Deadline.DueDate,
                    d.DaysLeft, d.Stage is not null)),
            ]));
    }

    private static async Task<Results<Ok<List<LegalReportResponse>>, ProblemHttpResult>> ListReportsAsync(
        Guid companyId, int year, LegalReports reports, HttpRequest request, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var found = await reports.ListAsync(companyId, year, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error.ToTypedProblem();
        }

        var texts = new FiscalTexts(request, translations);
        return TypedResults.Ok(found.Value.Select(r => new LegalReportResponse(
            r.Code,
            texts.Report(r.Code),
            r.Period == LegalReportPeriod.Year ? "year" : "range",
            [.. r.Formats.Select(f => new LegalReportFormatResponse(f.Code, texts.ReportFormat(r.Code, f.Code), f.Year, f.Version))])).ToList());
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> DownloadReportAsync(
        Guid companyId, string code, int? year, DateOnly? from, DateOnly? to, string? format, LegalReports reports,
        CancellationToken cancellationToken)
    {
        var file = await reports.GenerateAsync(
            companyId, code, new LegalReportRequest(year, from, to, string.IsNullOrEmpty(format) ? null : format), cancellationToken);
        return file.IsSuccess
            ? TypedResults.File(file.Value.Content.ToArray(), file.Value.ContentType, file.Value.FileName)
            : file.Error.ToTypedProblem();
    }
}

/// <summary>Los vencimientos de una empresa entre dos fechas.</summary>
/// <param name="Today">Hoy en el país de la empresa.</param>
public sealed record FiscalCalendarResponse(DateOnly Today, IReadOnlyList<FiscalDeadlineResponse> Items);

/// <summary>Un vencimiento del calendario fiscal.</summary>
/// <param name="Name">Nombre de la obligación en el idioma de la petición.</param>
/// <param name="DaysLeft">Negativo si ya venció.</param>
/// <param name="Alert">Está dentro del plazo en que se avisa.</param>
public sealed record FiscalDeadlineResponse(
    string Obligation, string Name, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, int DaysLeft, bool Alert);

/// <summary>Un reporte legal que ofrece el paquete del país.</summary>
/// <param name="Period"><c>year</c> o <c>range</c>.</param>
/// <param name="Formats">Los que tiene para el año pedido; ninguno si es un solo archivo sin formatos o si faltan los de ese año.</param>
public sealed record LegalReportResponse(string Code, string Name, string Period, IReadOnlyList<LegalReportFormatResponse> Formats);

/// <summary>Un formato de un reporte legal.</summary>
/// <param name="Year">Año gravable para el que se definió; <c>null</c> = cualquiera.</param>
/// <param name="Version">Versión oficial del formato.</param>
public sealed record LegalReportFormatResponse(string Code, string Name, int? Year, int Version);
