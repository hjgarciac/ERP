namespace Erp.Localization.Abstractions.Rates;

/// <summary>
/// Fuente automática de tasas. La implementan los paquetes de país; cada tenant elige cuál alimenta cada tipo de tasa. La
/// ejecuta Erp.Worker fuera de toda transacción, una vez por pasada para todos los tenants: no debe depender de ninguno.
/// </summary>
public interface IExchangeRateProvider
{
    /// <summary>Código estable (a-z, 0-9, «_» y «.»): lo guarda la configuración de cada tenant.</summary>
    string Code { get; }

    /// <summary>
    /// Tasas con fecha valor entre ambos días, incluidos. Se piden días ya leídos para recuperar los que falten: repetir una
    /// tasa no la duplica. Un día sin publicar simplemente no viene. Si la fuente falla, lanza.
    /// </summary>
    Task<IReadOnlyList<ProvidedRate>> GetRatesAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <summary>Una unidad de <paramref name="From"/> vale <paramref name="Rate"/> de <paramref name="To"/>.</summary>
/// <param name="From">Moneda de origen (ISO 4217).</param>
/// <param name="To">Moneda de destino (ISO 4217).</param>
/// <param name="ValueDate">Fecha valor que publica la fuente.</param>
/// <param name="ValueTime">Hora local desde la que rige; medianoche si vale todo el día.</param>
/// <param name="Rate">Valor, con todos los decimales publicados.</param>
public sealed record ProvidedRate(string From, string To, DateOnly ValueDate, TimeOnly ValueTime, decimal Rate);
