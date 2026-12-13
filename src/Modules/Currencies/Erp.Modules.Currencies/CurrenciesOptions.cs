using System.ComponentModel.DataAnnotations;

namespace Erp.Modules.Currencies;

/// <summary>Sección <c>Currencies</c> de la configuración.</summary>
public sealed class CurrenciesOptions
{
    public const string SectionName = "Currencies";

    /// <summary>Añade una fuente de tasas inventadas, para desarrollo y pruebas.</summary>
    public bool SimulatedProvider { get; set; }

    public RateFeedSettings RateFeed { get; set; } = new();

    /// <summary>Trabajo que trae las tasas de las fuentes automáticas.</summary>
    public sealed class RateFeedSettings
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        [Range(1, 1440)]
        public int IntervalMinutes { get; set; } = 60;

        /// <summary>Días anteriores que se vuelven a pedir, para recuperar los que falten.</summary>
        [Range(0, 60)]
        public int LookbackDays { get; set; } = 7;

        /// <summary>Días siguientes: hay fuentes que publican por adelantado.</summary>
        [Range(0, 30)]
        public int LookaheadDays { get; set; } = 4;
    }
}
