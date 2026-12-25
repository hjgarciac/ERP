namespace Erp.Modules.Localization;

/// <summary>Sección <c>Localization:FiscalCalendar</c>: avisos de los vencimientos fiscales.</summary>
public sealed class FiscalCalendarOptions
{
    public const string SectionName = "Localization:FiscalCalendar";

    private static readonly int[] DefaultDaysBefore = [15, 5, 1, 0];

    /// <summary>Trabajo que avisa. Solo en Erp.Worker.</summary>
    public bool Enabled { get; set; }

    public int IntervalMinutes { get; set; } = 60;

    /// <summary>Con cuántos días de anticipación se avisa, una vez cada uno; 0 = el mismo día. Vacío = 15, 5, 1 y 0.</summary>
    public IReadOnlyList<int> DaysBefore { get; set; } = [];

    internal IReadOnlyList<int> Stages => DaysBefore.Count > 0 ? DaysBefore : DefaultDaysBefore;

    internal bool IsValid => IntervalMinutes is >= 1 and <= 1440 && DaysBefore.All(d => d is >= 0 and <= 180);

    /// <summary>El aviso que corresponde a esos días; <c>null</c> si aún falta mucho o ya venció.</summary>
    internal int? StageOf(int daysLeft) => daysLeft < 0 ? null : Stages.Where(d => d >= daysLeft).Select(d => (int?)d).Min();
}
