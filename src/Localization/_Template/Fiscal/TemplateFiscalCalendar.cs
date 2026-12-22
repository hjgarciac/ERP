using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Fiscal;

namespace Erp.Localization.XX.Fiscal;

/// <summary>Una declaración mensual que vence el 15 del mes siguiente.</summary>
// TODO-LEGAL: obligaciones y fechas; en muchos países dependen del número de identificación de la empresa.
internal sealed class TemplateFiscalCalendar : IFiscalCalendar
{
    public const string SalesTax = "xx.sales_tax";

    private const int DueDay = 15;

    public IReadOnlyList<FiscalDeadline> GetDeadlines(CompanyProfile company, DateOnly from, DateOnly to)
    {
        var deadlines = new List<FiscalDeadline>();
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= to; month = month.AddMonths(1))
        {
            var due = month.AddDays(DueDay - 1);
            if (due >= from && due <= to)
            {
                deadlines.Add(new FiscalDeadline(SalesTax, month.AddMonths(-1), month.AddDays(-1), due));
            }
        }

        return deadlines;
    }
}
