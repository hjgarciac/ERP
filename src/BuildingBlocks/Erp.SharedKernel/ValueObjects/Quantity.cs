using System.Globalization;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.SharedKernel.ValueObjects;

/// <summary>
/// Cantidad en una unidad de medida. Usa <see cref="decimal"/>; escala máxima 6 (<c>numeric(19,6)</c>).
/// </summary>
public sealed record Quantity
{
    public const int MaxDecimalPlaces = 6;

    public Quantity(decimal value, string unitOfMeasure)
    {
        if (string.IsNullOrWhiteSpace(unitOfMeasure))
        {
            throw new DomainException(Error.Validation(
                "quantity.unit_required", "La unidad de medida es obligatoria."));
        }

        if (decimal.Round(value, MaxDecimalPlaces) != value)
        {
            throw new DomainException(Error.Validation(
                "quantity.too_many_decimals",
                $"La cantidad admite como máximo {MaxDecimalPlaces} decimales."));
        }

        Value = value;
        UnitOfMeasure = unitOfMeasure;
    }

    public decimal Value { get; }

    public string UnitOfMeasure { get; }

    public static Quantity operator +(Quantity left, Quantity right) => Add(left, right);

    public static Quantity operator -(Quantity left, Quantity right) => Subtract(left, right);

    public static Quantity Add(Quantity left, Quantity right)
    {
        EnsureSameUnit(left, right);
        return new Quantity(left.Value + right.Value, left.UnitOfMeasure);
    }

    public static Quantity Subtract(Quantity left, Quantity right)
    {
        EnsureSameUnit(left, right);
        return new Quantity(left.Value - right.Value, left.UnitOfMeasure);
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Value} {UnitOfMeasure}");

    private static void EnsureSameUnit(Quantity left, Quantity right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (!string.Equals(left.UnitOfMeasure, right.UnitOfMeasure, StringComparison.Ordinal))
        {
            throw new DomainException(Error.Validation(
                "quantity.unit_mismatch",
                "No se pueden operar cantidades en unidades distintas; convierta primero."));
        }
    }
}
