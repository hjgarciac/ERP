using Erp.Localization.Abstractions.Companies;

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

internal sealed class EmptyFiscalCalendar : IFiscalCalendar
{
    public IReadOnlyList<FiscalDeadline> GetDeadlines(CompanyProfile company, DateOnly from, DateOnly to) => [];
}
