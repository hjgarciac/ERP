using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.SharedKernel.ValueObjects;

/// <summary>
/// Moneda con su política de redondeo. Los datos concretos (códigos, decimales) vienen de configuración,
/// nunca se codifican en el núcleo.
/// </summary>
public sealed record Currency
{
    /// <summary>Máximo de decimales que admite la columna de dinero <c>numeric(19,4)</c>.</summary>
    public const int MaxDecimalPlaces = 4;

    public Currency(string code, int decimalPlaces, MidpointRounding rounding = MidpointRounding.AwayFromZero)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
        {
            throw new DomainException(Error.Validation(
                "money.currency.invalid_code", "El código de moneda debe tener 3 letras mayúsculas (ISO 4217)."));
        }

        if (decimalPlaces is < 0 or > MaxDecimalPlaces)
        {
            throw new DomainException(Error.Validation(
                "money.currency.invalid_decimal_places",
                $"Los decimales de la moneda deben estar entre 0 y {MaxDecimalPlaces}."));
        }

        if (!Enum.IsDefined(rounding))
        {
            throw new DomainException(Error.Validation(
                "money.currency.invalid_rounding", "Política de redondeo no válida."));
        }

        Code = code;
        DecimalPlaces = decimalPlaces;
        Rounding = rounding;
    }

    /// <summary>Código ISO 4217 (tres letras mayúsculas).</summary>
    public string Code { get; }

    /// <summary>Decimales de la unidad menor de la moneda.</summary>
    public int DecimalPlaces { get; }

    /// <summary>Regla para el punto medio al redondear a <see cref="DecimalPlaces"/>.</summary>
    public MidpointRounding Rounding { get; }

    public override string ToString() => Code;
}
