using Erp.Modules.Localization.Domain;

namespace Erp.Modules.Localization;

/// <summary>Sección <c>Localization:Fiscal</c>: transmisión de documentos electrónicos (ADR-0030).</summary>
public sealed class FiscalOptions
{
    public const string SectionName = "Localization:Fiscal";

    /// <summary>Trabajo que reintenta y consulta. Solo en Erp.Worker.</summary>
    public bool Enabled { get; set; }

    public int IntervalSeconds { get; set; } = 30;

    /// <summary>Lo que se espera a un proveedor antes de darlo por no contestado.</summary>
    public int ProviderTimeoutSeconds { get; set; } = 60;

    /// <summary>Lo que un worker tiene para terminar un paso; debe superar la espera al proveedor.</summary>
    public int LeaseSeconds { get; set; } = 300;

    public int RetryBaseSeconds { get; set; } = 30;

    public int RetryMaxSeconds { get; set; } = 1800;

    /// <summary>Tiempo sin poder transmitir un documento hasta pasarlo a contingencia.</summary>
    public int ContingencyAfterMinutes { get; set; } = 60;

    /// <summary>
    /// Deja usar proveedores simulados en cualquier tenant. Solo en desarrollo: en producción los usan los tenants de prueba y de
    /// demostración, que ya vienen marcados.
    /// </summary>
    public bool AllowSimulated { get; set; }

    /// <summary>
    /// Buzón que recibe los documentos de los ambientes simulado y de pruebas, y los de un tenant de prueba: nunca le llegan al tercero.
    /// </summary>
    public string? TestMailbox { get; set; }

    /// <summary>
    /// Cuentas del dueño del ERP con cada proveedor, por código: es el contrato predeterminado. Las credenciales llegan por la
    /// configuración segura del despliegue, nunca por un archivo del repositorio.
    /// </summary>
    public IDictionary<string, ProviderAccount> Accounts { get; } = new Dictionary<string, ProviderAccount>(StringComparer.Ordinal);

    internal bool IsValid =>
        IntervalSeconds is >= 5 and <= 3600 && ProviderTimeoutSeconds is >= 1 and <= 600 && LeaseSeconds > ProviderTimeoutSeconds &&
        RetryBaseSeconds >= 1 && RetryMaxSeconds >= RetryBaseSeconds && ContingencyAfterMinutes >= 1;

    internal FiscalSchedule Schedule => new(
        TimeSpan.FromSeconds(LeaseSeconds),
        TimeSpan.FromSeconds(RetryBaseSeconds),
        TimeSpan.FromSeconds(RetryMaxSeconds),
        TimeSpan.FromMinutes(ContingencyAfterMinutes));

    public sealed class ProviderAccount
    {
        public IDictionary<string, string> Settings { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

        public IDictionary<string, string> Secrets { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
