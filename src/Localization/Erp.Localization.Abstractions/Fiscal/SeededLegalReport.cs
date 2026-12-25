using System.Globalization;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>
/// Reporte tabular cuyos formatos son datos del paquete (<c>report-formats.json</c>): cambiar una columna o publicar el formato de otro
/// año no toca código. El paquete solo declara su código y si es anual.
/// </summary>
public abstract class SeededLegalReport(LocalizationRegistry registry) : ILegalReport
{
    public abstract string Code { get; }

    public virtual LegalReportPeriod Period => LegalReportPeriod.Range;

    public bool UsesMovements => false;

    public IReadOnlyList<LegalReportFormat> GetFormats(CompanyProfile company, int year) =>
        [.. Formats(company, year).Select(f => new LegalReportFormat(f.Code, f.Year, f.Version, [.. f.Documents.Keys.Order(StringComparer.Ordinal)]))];

    public Result<LegalReportFile> Generate(LegalReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var year = input.To.Year;
        var formats = Formats(input.Company, year);
        var format = input.Format is null && formats.Count == 1 ? formats[0] : formats.FirstOrDefault(f => f.Code == input.Format);
        if (format is null)
        {
            return Result.Failure<LegalReportFile>(input.Format is null && formats.Count > 1
                ? LegalReportErrors.FormatRequired
                : LegalReportErrors.FormatNotFound.With("format", input.Format ?? string.Empty).With("year", year));
        }

        var period = Period == LegalReportPeriod.Year
            ? year.ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{input.From:yyyyMMdd}-{input.To:yyyyMMdd}");
        return TabularReport.Write(format, input, Data(input.Company), $"{Code}-{format.Code}-{period}.csv");
    }

    /// <summary>
    /// Uno por código. En un reporte anual cada año necesita el suyo: usar el del anterior sin que nadie lo haya revisado sería presentar
    /// un formato derogado.
    /// </summary>
    private List<ReportFormatSeed> Formats(CompanyProfile company, int year) =>
    [
        .. Data(company).ReportFormats
            .Where(f => f.Report == Code && (f.Year == year || (f.Year is null && Period != LegalReportPeriod.Year)))
            .GroupBy(f => f.Code, StringComparer.Ordinal)
            .Select(g => g.OrderBy(f => f.Year is null).First()),
    ];

    private PackageData Data(CompanyProfile company) => registry.DataOf(company);
}
