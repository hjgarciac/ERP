using System.ComponentModel.DataAnnotations;

namespace Erp.Modules.Organization;

/// <summary>Sección <c>Organization</c> de la configuración.</summary>
public sealed class OrganizationOptions
{
    public const string SectionName = "Organization";

    /// <summary>Añade tipos de documento de ejemplo, para desarrollo y pruebas mientras ningún módulo emita documentos.</summary>
    public bool SampleDocumentTypes { get; set; }

    public NumberingAlertsSettings NumberingAlerts { get; set; } = new();

    /// <summary>Trabajo que avisa de las series por agotarse o vencer.</summary>
    public sealed class NumberingAlertsSettings
    {
        /// <summary>Solo en Erp.Worker.</summary>
        public bool Enabled { get; set; }

        [Range(1, 1440)]
        public int IntervalMinutes { get; set; } = 60;
    }
}
