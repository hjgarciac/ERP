using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Modules.Currencies.Contracts;

/// <summary>Monedas con los decimales y el redondeo que configuró el tenant actual.</summary>
public interface ICurrenciesApi
{
    /// <summary>
    /// La moneda, esté habilitada o no (un documento antiguo puede usar una que ya no lo está); sin configuración propia, con
    /// los decimales de ISO 4217 y redondeo comercial. <c>null</c> si el código no existe.
    /// </summary>
    Task<Currency?> FindAsync(string code, CancellationToken cancellationToken);

    /// <summary>Las que se pueden usar hoy, por código.</summary>
    Task<IReadOnlyList<Currency>> ListEnabledAsync(CancellationToken cancellationToken);
}

/// <summary>Convierte importes con las tasas del tenant actual.</summary>
public interface ICurrencyConverter
{
    /// <summary>
    /// Usa la última tasa registrada hasta esa fecha y hora. Si no es del mismo día, <see cref="AppliedRate.IsStale"/> lo
    /// advierte y quien llama decide. Nunca usa una tasa posterior; sin ninguna, falla con
    /// <c>currencies.rate.not_available</c>.
    /// </summary>
    Task<Result<CurrencyConversion>> ConvertAsync(ConversionRequest request, CancellationToken cancellationToken);
}

/// <summary>Conversión que se pide.</summary>
/// <param name="Amount">Importe en <paramref name="From"/>.</param>
/// <param name="From">Moneda de origen (ISO 4217).</param>
/// <param name="To">Moneda de destino (ISO 4217).</param>
/// <param name="Date">Fecha del documento, en la zona horaria de la sucursal.</param>
/// <param name="Time">Hora del documento, en la misma zona.</param>
/// <param name="RateType">Tipo de tasa (<see cref="RateTypes"/> o uno propio del tenant).</param>
public sealed record ConversionRequest(decimal Amount, string From, string To, DateOnly Date, TimeOnly Time, string RateType);

/// <summary>Resultado de una conversión.</summary>
/// <param name="ExactAmount">Sin redondear, para seguir calculando.</param>
/// <param name="Amount">Redondeado con la política de la moneda de destino.</param>
/// <param name="Rate">Tasa usada: el documento guarda su id. <c>null</c> si las dos monedas son la misma.</param>
public sealed record CurrencyConversion(decimal ExactAmount, Money Amount, AppliedRate? Rate);

/// <summary>Tasa con la que se convirtió: una unidad de <paramref name="From"/> vale <paramref name="Rate"/> de <paramref name="To"/>.</summary>
/// <param name="Id">Identifica la tasa exacta: corregirla crea otra.</param>
/// <param name="From">Moneda de origen de la tasa registrada.</param>
/// <param name="To">Moneda de destino de la tasa registrada.</param>
/// <param name="RateType">Tipo de tasa.</param>
/// <param name="ValueDate">Fecha valor.</param>
/// <param name="ValueTime">Hora desde la que rige ese día.</param>
/// <param name="Rate">Valor registrado.</param>
/// <param name="Inverted">La tasa está registrada en el sentido contrario: se dividió por ella.</param>
/// <param name="AgeInDays">Días entre la fecha valor y la pedida.</param>
public sealed record AppliedRate(
    Guid Id,
    string From,
    string To,
    string RateType,
    DateOnly ValueDate,
    TimeOnly ValueTime,
    decimal Rate,
    bool Inverted,
    int AgeInDays)
{
    /// <summary>No había tasa del día y se usó la última anterior.</summary>
    public bool IsStale => AgeInDays > 0;
}

/// <summary>Tipos de tasa que todo tenant tiene.</summary>
public static class RateTypes
{
    public const string Official = "official";
    public const string Commercial = "commercial";
    public const string Internal = "internal";

    public static IReadOnlyList<string> Standard { get; } = [Official, Commercial, Internal];
}
