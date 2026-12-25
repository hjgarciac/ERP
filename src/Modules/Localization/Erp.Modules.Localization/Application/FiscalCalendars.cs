using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Localization.Abstractions.Packages;
using Erp.Modules.Localization.Domain;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Localization.Application;

/// <summary>Avisos de vencimientos ya dados en el tenant actual.</summary>
internal interface IFiscalAlertStore
{
    /// <summary>El día de hoy en una zona horaria IANA.</summary>
    Task<DateOnly> GetTodayAsync(string timeZone, CancellationToken cancellationToken);

    /// <summary>Guarda el aviso y lo que publique <paramref name="publish"/> en la misma transacción.</summary>
    /// <returns><c>false</c> si ya se había dado.</returns>
    Task<bool> TryAddAsync(FiscalDeadlineAlert alert, Action publish, CancellationToken cancellationToken);
}

/// <summary>Vencimiento de una empresa visto hoy.</summary>
/// <param name="DaysLeft">Negativo si ya venció.</param>
/// <param name="Stage">Aviso que le corresponde hoy; <c>null</c> si ninguno.</param>
internal sealed record UpcomingDeadline(FiscalDeadline Deadline, int DaysLeft, int? Stage);

/// <summary>Calendario fiscal de una empresa, con el día de hoy de su país.</summary>
internal sealed class FiscalCalendars(
    ILocalizationExtensions extensions, LocalizationRegistry registry, IFiscalAlertStore store, IOptions<FiscalCalendarOptions> options,
    TimeProvider clock)
{
    /// <summary>Hoy en el país del paquete; sin paquete, en UTC.</summary>
    public async Task<DateOnly> TodayAsync(CompanyProfile company, CancellationToken cancellationToken) =>
        company.Package is { } active && registry.Find(active.Code) is { } package
            ? await store.GetTodayAsync(package.Manifest.Formats.TimeZone, cancellationToken)
            : DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public IReadOnlyList<UpcomingDeadline> List(CompanyProfile company, DateOnly today, DateOnly from, DateOnly to) =>
    [
        .. extensions.Get<IFiscalCalendar>(company.Package).GetDeadlines(company, from, to).Select(d =>
        {
            var daysLeft = d.DueDate.DayNumber - today.DayNumber;
            return new UpcomingDeadline(d, daysLeft, options.Value.StageOf(daysLeft));
        }),
    ];

    /// <summary>Los que hay que avisar hoy.</summary>
    public IReadOnlyList<UpcomingDeadline> ListAlerts(CompanyProfile company, DateOnly today) =>
        [.. List(company, today, today, today.AddDays(options.Value.Stages.Max())).Where(d => d.Stage is not null)];
}
