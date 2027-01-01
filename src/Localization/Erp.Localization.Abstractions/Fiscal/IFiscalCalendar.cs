using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;

namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>Vencimiento de una obligación.</summary>
/// <param name="Code">Obligación; su nombre es la traducción <c>localization.obligations.{code}</c>.</param>
/// <param name="PeriodStart">Primer día del periodo que se declara.</param>
/// <param name="PeriodEnd">Último día del periodo.</param>
/// <param name="DueDate">Último día para cumplir.</param>
public sealed record FiscalDeadline(string Code, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate);

/// <summary>Vencimientos fiscales de una empresa.</summary>
public interface IFiscalCalendar
{
    /// <summary>Los que vencen entre ambos días, incluidos, en orden de vencimiento.</summary>
    IReadOnlyList<FiscalDeadline> GetDeadlines(CompanyProfile company, DateOnly from, DateOnly to);
}

/// <summary>Calendario que el paquete trae como datos (<c>fiscal-calendar.json</c>); vacío si no lo trae.</summary>
internal sealed class SeededFiscalCalendar(LocalizationRegistry registry) : IFiscalCalendar
{
    public IReadOnlyList<FiscalDeadline> GetDeadlines(CompanyProfile company, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(company);
        return
        [
            .. registry.DataOf(company).FiscalDeadlines
                .Where(d => Applies(d, company.Fiscal))
                .Select(d => new FiscalDeadline(d.Obligation, d.PeriodStart, d.PeriodEnd, DueDate(d, company.Fiscal)))
                .Where(d => d.DueDate >= from && d.DueDate <= to)
                .OrderBy(d => d.DueDate).ThenBy(d => d.Code, StringComparer.Ordinal).ThenBy(d => d.PeriodStart),
        ];
    }

    /// <summary>La terminación más larga que coincide; <c>null</c> si ninguna.</summary>
    internal static DateOnly? FindEnding(IReadOnlyDictionary<string, DateOnly> dueDates, string? taxId)
    {
        for (var length = Math.Min(2, taxId?.Length ?? 0); length > 0; length--)
        {
            if (dueDates.TryGetValue(taxId![^length..], out var date))
            {
                return date;
            }
        }

        return dueDates.TryGetValue(FiscalDeadlineSeed.AnyEnding, out var any) ? any : null;
    }

    /// <summary>Si la identificación falta o no termina en cifras, el primero de todos: avisar antes de tiempo no hace daño.</summary>
    private static DateOnly DueDate(FiscalDeadlineSeed deadline, CompanyFiscalData fiscal)
    {
        // Sin el dígito no se sabe la última cifra: la del número sería la fecha de otra empresa.
        var taxId = !deadline.IncludesCheckDigit ? fiscal.TaxId
            : string.IsNullOrEmpty(fiscal.TaxIdCheckDigit) ? null
            : fiscal.TaxId + fiscal.TaxIdCheckDigit;
        return FindEnding(deadline.DueDates, taxId) ?? deadline.DueDates.Values.Min();
    }

    private static bool Applies(FiscalDeadlineSeed deadline, CompanyFiscalData fiscal) => deadline.AppliesTo is null ||
        deadline.AppliesTo.All(a => fiscal.AttributesOn(a.Key, deadline.PeriodEnd).Intersect(a.Value, StringComparer.Ordinal).Any());
}
