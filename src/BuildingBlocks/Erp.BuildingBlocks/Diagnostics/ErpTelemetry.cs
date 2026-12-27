using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Erp.BuildingBlocks.Diagnostics;

/// <summary>
/// Fuente de trazas, medidor y atributos propios del ERP. Los hosts los exportan por OTLP; en las herramientas nadie los escucha y no
/// cuestan nada. En trazas, métricas y logs solo van identificadores: nunca nombres, correos, documentos de identidad ni direcciones IP.
/// </summary>
public static class ErpTelemetry
{
    /// <summary>Nombre de la fuente de trazas y del medidor.</summary>
    public const string Name = "Erp";

    public const string TenantId = "tenant_id";

    public const string CorrelationId = "correlation_id";

    /// <summary>Valor de <see cref="TenantId"/> en las métricas de lo que no es de un tenant.</summary>
    public const string NoTenant = "none";

    public static ActivitySource Source { get; } = new(Name);

    public static Meter Meter { get; } = new(Name);

    /// <summary>
    /// Marca la traza en curso con el tenant. Se marca el objeto y no el contexto asíncrono: así lo ve también quien abrió la traza, aunque
    /// el tenant se haya establecido más adentro.
    /// </summary>
    public static void TagTenant(Guid tenantId) => Activity.Current?.SetTag(TenantId, tenantId.ToString());

    public static void TagCorrelation(string correlationId) => Activity.Current?.SetTag(CorrelationId, correlationId);

    /// <summary>El atributo de esta traza o de la más cercana que la contiene en este proceso.</summary>
    public static string? Find(Activity? activity, string tag)
    {
        for (var current = activity; current is not null; current = current.Parent)
        {
            if (current.GetTagItem(tag) is string value)
            {
                return value;
            }
        }

        return null;
    }
}
