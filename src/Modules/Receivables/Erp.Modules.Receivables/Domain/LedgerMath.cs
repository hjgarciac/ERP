using Erp.Modules.Receivables.Contracts;

namespace Erp.Modules.Receivables.Domain;

/// <summary>Lo que hace falta de una partida para aplicarla o revaluarla.</summary>
/// <param name="Amount">Importe original en su moneda (positivo).</param>
/// <param name="Applied">Lo ya aplicado, en su moneda.</param>
/// <param name="BaseAmount">Importe original en la moneda de la empresa.</param>
/// <param name="BaseApplied">Valor en la moneda de la empresa de lo ya aplicado.</param>
public readonly record struct ItemBalance(decimal Amount, decimal Applied, decimal BaseAmount, decimal BaseApplied)
{
    public decimal Balance => Amount - Applied;

    /// <summary>Valor en libros (en la moneda de la empresa) de lo que queda abierto.</summary>
    public decimal CarriedBase => BaseAmount - BaseApplied;
}

/// <summary>Una aplicación calculada: cuánto se descuenta de cada partida y la diferencia en cambio realizada.</summary>
/// <param name="ChargeAmount">En la moneda del cargo.</param>
/// <param name="CreditAmount">En la moneda del abono.</param>
/// <param name="ChargeBase">Valor en libros que sale del cargo.</param>
/// <param name="CreditBase">Valor en libros que sale del abono.</param>
/// <param name="Difference">Diferencia en cambio realizada, en la moneda de la empresa: positiva = ingreso, negativa = gasto.</param>
public sealed record AllocationAmounts(decimal ChargeAmount, decimal CreditAmount, decimal ChargeBase, decimal CreditBase, decimal Difference);

/// <summary>
/// Reglas de dinero de la cartera, sin base de datos. Toda partida lleva su importe en su moneda y su valor en libros en la moneda
/// de la empresa (con la tasa del documento); al aplicar, cada lado entrega la parte proporcional de su valor en libros y la
/// diferencia entre ambos es la diferencia en cambio realizada.
/// </summary>
public static class LedgerMath
{
    /// <summary>Decimales de los valores en la moneda de la empresa (como <c>numeric(19,4)</c>).</summary>
    public const int BaseDecimals = 4;

    /// <summary>
    /// Valor en libros que sale de una partida al aplicarle <paramref name="portion"/> (en su moneda). Si con ella queda saldada,
    /// sale todo lo que le quedaba, para que la partida cierre en cero exacto; si no, la proporción redondeada.
    /// </summary>
    public static decimal BasePortion(ItemBalance item, decimal portion)
    {
        if (portion <= 0 || portion > item.Balance)
        {
            throw new ArgumentOutOfRangeException(nameof(portion), portion, "La porción debe ser positiva y no superar el saldo.");
        }

        return portion == item.Balance
            ? item.CarriedBase
            : decimal.Round(item.BaseAmount * portion / item.Amount, BaseDecimals, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Diferencia realizada desde el punto de vista de la empresa: en lo que se cobra, recibir más valor que el que tenía la
    /// factura es ingreso; en lo que se paga, entregar más valor que el que tenía la factura es gasto.
    /// </summary>
    public static decimal Gain(LedgerSide side, decimal chargeBase, decimal creditBase) =>
        side == LedgerSide.Receivable ? creditBase - chargeBase : chargeBase - creditBase;

    /// <summary>Aplica <paramref name="chargeAmount"/> del cargo con <paramref name="creditAmount"/> del abono.</summary>
    public static AllocationAmounts Allocate(LedgerSide side, ItemBalance charge, ItemBalance credit, decimal chargeAmount, decimal creditAmount)
    {
        var chargeBase = BasePortion(charge, chargeAmount);
        var creditBase = BasePortion(credit, creditAmount);
        return new AllocationAmounts(chargeAmount, creditAmount, chargeBase, creditBase, Gain(side, chargeBase, creditBase));
    }

    /// <summary>
    /// Signo de una partida en el balance de la empresa: lo que le deben (cargo por cobrar, anticipo a un proveedor) es activo
    /// (+1); lo que debe (cargo por pagar, anticipo de un cliente) es pasivo (−1).
    /// </summary>
    public static int AssetSign(LedgerSide side, LedgerNature nature) =>
        (side == LedgerSide.Receivable) == (nature == LedgerNature.Charge) ? 1 : -1;

    /// <summary>
    /// Diferencia no realizada al revaluar el saldo abierto con la tasa de cierre: lo que sube un activo o baja un pasivo es
    /// ingreso.
    /// </summary>
    /// <returns>El nuevo valor del saldo y la diferencia con signo (positiva = ingreso).</returns>
    public static (decimal Revalued, decimal Difference) Revalue(LedgerSide side, LedgerNature nature, ItemBalance item, decimal closingRate)
    {
        var revalued = decimal.Round(item.Balance * closingRate, BaseDecimals, MidpointRounding.AwayFromZero);
        return (revalued, AssetSign(side, nature) * (revalued - item.CarriedBase));
    }

    /// <summary>
    /// Reparte vencimientos en otra moneda (saldo indexado) en proporción a <paramref name="total"/>; el último lleva la diferencia
    /// de redondeo para que sumen exactamente.
    /// </summary>
    public static IReadOnlyList<LedgerInstallment> Rescale(IReadOnlyList<LedgerInstallment> installments, decimal total, int decimals)
    {
        ArgumentNullException.ThrowIfNull(installments);
        var original = installments.Sum(i => i.Amount);
        if (installments.Count == 0 || original == 0)
        {
            return installments;
        }

        var result = new List<LedgerInstallment>();
        var assigned = 0m;
        for (var i = 0; i < installments.Count; i++)
        {
            var amount = i == installments.Count - 1
                ? total - assigned
                : decimal.Round(total * installments[i].Amount / original, decimals, MidpointRounding.AwayFromZero);
            assigned += amount;
            result.Add(installments[i] with { Amount = amount });
        }

        return result;
    }
}

/// <summary>Rangos de antigüedad de la cartera, en días vencidos.</summary>
public enum AgingBucket
{
    /// <summary>Aún no vence.</summary>
    Current = 0,
    Days1To30 = 1,
    Days31To60 = 2,
    Days61To90 = 3,
    Over90 = 4,
}

/// <summary>Antigüedad: lo pagado cubre primero los vencimientos más antiguos.</summary>
public static class Aging
{
    public static AgingBucket BucketOf(DateOnly dueDate, DateOnly asOf) => (asOf.DayNumber - dueDate.DayNumber) switch
    {
        <= 0 => AgingBucket.Current,
        <= 30 => AgingBucket.Days1To30,
        <= 60 => AgingBucket.Days31To60,
        <= 90 => AgingBucket.Days61To90,
        _ => AgingBucket.Over90,
    };

    /// <summary>Lo que queda de cada vencimiento después de cubrir <paramref name="applied"/> en orden de vencimiento.</summary>
    public static IReadOnlyList<(DateOnly DueDate, decimal Pending)> Pending(IEnumerable<(DateOnly DueDate, decimal Amount)> installments, decimal applied)
    {
        var left = applied;
        var result = new List<(DateOnly, decimal)>();
        foreach (var (due, amount) in installments.OrderBy(i => i.DueDate))
        {
            var covered = Math.Min(Math.Max(left, 0m), amount);
            left -= covered;
            if (amount - covered > 0)
            {
                result.Add((due, amount - covered));
            }
        }

        return result;
    }
}
