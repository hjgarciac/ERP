using Erp.Modules.Inventory.Contracts;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>
/// Valora los movimientos de un documento con el promedio vigente de su llave, dentro de su transacción, y deja pedido el
/// recálculo cuando el orden de llegada no es el de las fechas (documento retroactivo) o cuando entra mercancía que cubre
/// salidas sin existencias.
/// </summary>
internal sealed class LedgerCosting(LedgerTransaction work)
{
    public const string Retroactive = "retroactive";
    public const string NegativeStock = "negative_stock";

    public async Task<IReadOnlyDictionary<NewMovement, CostedValue>> ValueAsync(IReadOnlyList<NewMovement> movements)
    {
        var rows = await work.LockCostsAsync([.. movements.Select(m => m.CostKey).Distinct()]);
        var valued = new Dictionary<NewMovement, CostedValue>(ReferenceEqualityComparer.Instance);
        var recalculations = new Dictionary<Guid, RecalculationRequest>();

        // En el orden del documento: en una transferencia, la salida va antes que su entrada.
        foreach (var movement in movements)
        {
            var row = rows[movement.CostKey];
            var date = movement.Line.PostingDate;
            if (row.LastPostingDate > date)
            {
                Request(recalculations, row, date, Retroactive);
            }

            row.LastPostingDate = row.LastPostingDate is { } last && last > date ? last : date;
            valued[movement] = movement.QtyBase < 0 ? Issue(row, movement) : Receive(row, movement, valued, recalculations);
        }

        await work.SaveCostsAsync(rows.Values);
        await work.RequestRecalculationsAsync(recalculations.Values);
        return valued;
    }

    private static CostedValue Issue(CostRow row, NewMovement movement)
    {
        var quantity = -movement.QtyBase;
        var (value, _) = row.State.PriceIssue(quantity);
        row.State = row.State.Issue(quantity, value);
        if (row.State.Quantity < 0 && (row.RecostFrom is null || row.RecostFrom > movement.Line.PostingDate))
        {
            // Salió sin existencias al último costo: cuando llegue mercancía se recalcula desde aquí.
            row.RecostFrom = movement.Line.PostingDate;
        }

        return new CostedValue(row.Id, -value, CostRounding.UnitCostOf(value, quantity), CostBasis.Average);
    }

    private static CostedValue Receive(
        CostRow row, NewMovement movement, Dictionary<NewMovement, CostedValue> valued, Dictionary<Guid, RecalculationRequest> recalculations)
    {
        var quantity = movement.QtyBase;
        var (value, basis) = movement switch
        {
            { Kind: MovementKind.TransferIn, Pair: { } issue } => (-valued[issue].Value, CostBasis.Transfer),
            { Line.UnitCost: { } cost } => (CostRounding.Value(quantity * cost), CostBasis.Document),
            _ => (CostRounding.Value(quantity * row.State.CurrentCost), CostBasis.Average),
        };

        if (row.State.Quantity < 0 && row.RecostFrom is { } since)
        {
            Request(recalculations, row, since, NegativeStock);
        }

        row.State = row.State.Receive(quantity, value);
        if (row.State.Quantity >= 0)
        {
            row.RecostFrom = null;
        }

        var unitCost = basis == CostBasis.Document ? movement.Line.UnitCost!.Value : CostRounding.UnitCostOf(value, quantity);
        return new CostedValue(row.Id, value, unitCost, basis);
    }

    private static void Request(Dictionary<Guid, RecalculationRequest> requests, CostRow row, DateOnly from, string reason)
    {
        if (!requests.TryGetValue(row.Id, out var existing) || existing.FromDate > from)
        {
            requests[row.Id] = new RecalculationRequest(row.Id, row.Key, from, reason);
        }
    }
}
