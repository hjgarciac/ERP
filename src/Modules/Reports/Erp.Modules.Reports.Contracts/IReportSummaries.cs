namespace Erp.Modules.Reports.Contracts;

/// <summary>Tablas de resumen diarias de las que salen los reportes. Las mantiene el worker con los avisos de cada módulo.</summary>
public interface IReportSummaries
{
    /// <summary>
    /// Vacía los resúmenes del tenant y los calcula otra vez desde los documentos y los movimientos. Para herramientas que cargan datos
    /// sin publicar avisos y para corregir una diferencia.
    /// </summary>
    /// <returns>Días calculados.</returns>
    Task<int> RebuildAsync(CancellationToken cancellationToken);
}
