namespace Erp.Modules.Inventory.Domain;

/// <summary>Redondeos del costeo: el valor es dinero (4 decimales) y el costo unitario lleva 8. Lejos del cero en el empate.</summary>
internal static class CostRounding
{
    public const int ValueDecimals = 4;
    public const int UnitCostDecimals = 8;

    public static decimal Value(decimal value) => decimal.Round(value, ValueDecimals, MidpointRounding.AwayFromZero);

    public static decimal UnitCost(decimal cost) => decimal.Round(cost, UnitCostDecimals, MidpointRounding.AwayFromZero);

    /// <summary>Costo unitario de un valor repartido en una cantidad (siempre positivo).</summary>
    public static decimal UnitCostOf(decimal value, decimal quantity) => quantity == 0 ? 0 : UnitCost(Math.Abs(value / quantity));
}

/// <summary>
/// Existencias valorizadas de una llave de costo (producto y empresa, o producto y almacén) con el promedio ponderado.
/// <para>
/// El valor se lleva aparte del promedio: así lo que sale cuando se acaba todo es exactamente lo que quedaba, sin residuos de
/// redondeo. Una salida sin existencias se valora al último costo conocido; la entrada que la cubra fija el nuevo promedio en
/// su propio costo (y el recálculo revalora esas salidas).
/// </para>
/// </summary>
/// <param name="Quantity">En la unidad base; negativa si se despachó sin existencias.</param>
/// <param name="Value">Valor total, 4 decimales.</param>
/// <param name="AverageCost">Promedio vigente por unidad base.</param>
/// <param name="LastCost">Costo unitario de la última entrada.</param>
internal readonly record struct CostState(decimal Quantity, decimal Value, decimal AverageCost, decimal LastCost)
{
    public static readonly CostState Empty = new(0, 0, 0, 0);

    /// <summary>Costo con que saldría ahora una unidad: el promedio si hay existencias, si no el último conocido.</summary>
    public decimal CurrentCost => Quantity > 0 ? AverageCost : LastCost;

    /// <summary>Entrada de <paramref name="quantity"/> unidades por <paramref name="value"/>.</summary>
    /// <param name="quantity">Positiva.</param>
    /// <param name="value">Ya redondeado; su costo unitario pasa a ser el último conocido.</param>
    public CostState Receive(decimal quantity, decimal value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var unitCost = CostRounding.UnitCostOf(value, quantity);
        var total = Quantity + quantity;
        if (Quantity <= 0)
        {
            // Lo que se debía se valora al costo de lo que llega: lo que sale después ya no arrastra el último costo.
            return new CostState(total, CostRounding.Value(total * unitCost), unitCost, unitCost);
        }

        var newValue = Value + value;
        return new CostState(total, newValue, CostRounding.UnitCostOf(newValue, total), unitCost);
    }

    /// <summary>Valor de una salida de <paramref name="quantity"/> unidades; no cambia el estado.</summary>
    /// <returns>Positivo: lo que sale, y la parte que no había, que se valoró al último costo.</returns>
    public (decimal Value, decimal Uncovered) PriceIssue(decimal quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        if (Quantity <= 0)
        {
            return (CostRounding.Value(quantity * LastCost), quantity);
        }

        if (quantity < Quantity)
        {
            return (CostRounding.Value(quantity * AverageCost), 0);
        }

        // Se lleva todo lo que había, por lo que valía, y lo que falta al último costo.
        var uncovered = quantity - Quantity;
        return (Value + CostRounding.Value(uncovered * LastCost), uncovered);
    }

    /// <summary>Salida ya valorada con <see cref="PriceIssue"/>.</summary>
    public CostState Issue(decimal quantity, decimal value)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        var remaining = Quantity - quantity;
        if (remaining == 0)
        {
            return this with { Quantity = 0, Value = 0 };
        }

        return remaining > 0
            ? this with { Quantity = remaining, Value = Value - value }
            : new CostState(remaining, Value - value, LastCost, LastCost);
    }
}

/// <summary>Cómo se valora un movimiento al recalcular.</summary>
public enum CostBasis
{
    /// <summary>Entrada con el costo de su documento (compra, saldo inicial, devolución...): no cambia.</summary>
    Document = 1,

    /// <summary>Salida, o ajuste de entrada sin costo: al promedio del momento.</summary>
    Average = 2,

    /// <summary>Entrada de una transferencia: vale lo que salió del origen.</summary>
    Transfer = 3,
}

/// <summary>Movimiento de una llave de costo, en el orden en que se valora (fecha contable y registro).</summary>
/// <param name="QtyBase">Con signo: negativa si sale.</param>
/// <param name="DocumentValue">Con <see cref="CostBasis.Document"/>, su valor fijo (positivo).</param>
/// <param name="PairId">Con <see cref="CostBasis.Transfer"/>, la salida de la que viene.</param>
/// <param name="CurrentValue">Valor vigente, con signo: el del libro o el de su última revaloración.</param>
internal sealed record CostedMovement(
    long Id, DateOnly PostingDate, decimal QtyBase, CostBasis Basis, decimal DocumentValue, long? PairId, decimal CurrentValue);

/// <param name="Value">Nuevo valor, con signo.</param>
internal sealed record Revaluation(CostedMovement Movement, decimal Value)
{
    public decimal UnitCost => CostRounding.UnitCostOf(Value, Movement.QtyBase);

    public decimal Difference => Value - Movement.CurrentValue;
}

/// <param name="State">Como queda la llave.</param>
/// <param name="Revaluations">Solo los movimientos cuyo valor cambió.</param>
/// <param name="UncoveredSince">Fecha de la salida más antigua que sigue sin existencias que la cubran.</param>
internal sealed record ReplayResult(CostState State, IReadOnlyList<Revaluation> Revaluations, DateOnly? UncoveredSince)
{
    /// <summary>Cambió el valor de salidas ya registradas: hay que avisar.</summary>
    public IReadOnlyList<Revaluation> AffectedIssues => [.. Revaluations.Where(r => r.Movement.QtyBase < 0)];
}

/// <summary>
/// Recalcula el promedio de una llave desde un estado conocido (el cierre anterior, o vacío), en orden de fecha contable. Es
/// lo mismo que hace cada movimiento al registrarse, más lo que entonces no se podía saber: el costo con que se cubrieron las
/// salidas sin existencias, y el lugar que ocupa un documento retroactivo.
/// </summary>
internal static class CostReplay
{
    /// <param name="start">Estado al empezar.</param>
    /// <param name="movements">Ordenados por fecha contable y luego por id.</param>
    /// <param name="externalTransferValue">Valor vigente (positivo) de una salida de transferencia de OTRA llave.</param>
    public static ReplayResult Run(
        CostState start, IReadOnlyList<CostedMovement> movements, Func<long, decimal?> externalTransferValue)
    {
        var state = start;
        var values = new Dictionary<long, decimal>();
        var pending = new List<PendingIssue>();
        foreach (var movement in movements)
        {
            if (movement.QtyBase < 0)
            {
                var quantity = -movement.QtyBase;
                var before = state;
                var (value, uncovered) = before.PriceIssue(quantity);
                state = before.Issue(quantity, value);
                values[movement.Id] = -value;
                if (uncovered > 0)
                {
                    pending.Add(new PendingIssue(movement, value - CostRounding.Value(uncovered * before.LastCost), uncovered));
                }

                continue;
            }

            var entering = movement.Basis switch
            {
                CostBasis.Document => movement.DocumentValue,
                CostBasis.Transfer when movement.PairId is { } pair =>
                    values.TryGetValue(pair, out var paired) ? -paired : externalTransferValue(pair) ?? movement.CurrentValue,
                _ => CostRounding.Value(movement.QtyBase * state.CurrentCost),
            };
            if (state.Quantity < 0 && pending.Count > 0)
            {
                Cover(pending, values, -state.Quantity, movement.QtyBase, CostRounding.UnitCostOf(entering, movement.QtyBase));
            }

            state = state.Receive(movement.QtyBase, entering);
            values[movement.Id] = entering;
        }

        var revaluations = movements
            .Where(m => values[m.Id] != m.CurrentValue)
            .Select(m => new Revaluation(m, values[m.Id]))
            .ToList();
        return new ReplayResult(state, revaluations, pending.Count == 0 ? null : pending.Min(p => p.Movement.PostingDate));
    }

    /// <summary>
    /// Llega mercancía con salidas pendientes: todas pasan a valer ese costo en su parte sin existencias, y las primeras
    /// quedan cubiertas del todo.
    /// </summary>
    private static void Cover(List<PendingIssue> pending, Dictionary<long, decimal> values, decimal owed, decimal arriving, decimal unitCost)
    {
        var covering = Math.Min(owed, arriving);
        foreach (var issue in pending)
        {
            values[issue.Movement.Id] = -(issue.CoveredValue + CostRounding.Value(issue.Uncovered * unitCost));
        }

        // Las más antiguas se cubren primero y ya no cambian.
        while (covering > 0 && pending.Count > 0)
        {
            var first = pending[0];
            var taken = Math.Min(first.Uncovered, covering);
            covering -= taken;
            if (taken == first.Uncovered)
            {
                pending.RemoveAt(0);
            }
            else
            {
                pending[0] = first with
                {
                    CoveredValue = first.CoveredValue + CostRounding.Value(taken * unitCost),
                    Uncovered = first.Uncovered - taken,
                };
            }
        }
    }

    /// <param name="CoveredValue">Valor de la parte que sí tenía existencias, o ya se cubrió.</param>
    /// <param name="Uncovered">Unidades que siguen sin cubrir.</param>
    private sealed record PendingIssue(CostedMovement Movement, decimal CoveredValue, decimal Uncovered);
}
