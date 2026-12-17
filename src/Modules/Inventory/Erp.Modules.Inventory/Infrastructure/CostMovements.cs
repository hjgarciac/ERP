using System.Data.Common;
using Erp.Modules.Inventory.Domain;

namespace Erp.Modules.Inventory.Infrastructure;

/// <summary>SQL compartido para leer movimientos valorados (recálculo, cierre y kardex).</summary>
internal static class CostMovements
{
    /// <summary>Valor vigente de <c>m</c>: el de su última revaloración, o el suyo.</summary>
    public const string CurrentValue =
        """
        coalesce((SELECT v.value FROM inventory.cost_revaluation AS v
                   WHERE v.tenant_id = m.tenant_id AND v.movement_id = m.id ORDER BY v.created_at DESC, v.id DESC LIMIT 1), m.value)
        """;

    /// <summary>Columnas que lee <see cref="Read"/>, desde <paramref name="first"/>.</summary>
    public const string Columns = $"m.id, m.posting_date, m.qty_base, m.cost_basis, m.value, m.unit_cost, m.pair_id, {CurrentValue}";

    /// <summary>
    /// Un movimiento anterior al costeo (sin valor) se toma por lo que dice su documento: las entradas a su costo, las salidas
    /// al promedio del momento.
    /// </summary>
    public static CostedMovement Read(DbDataReader r, int first = 0)
    {
        var quantity = r.GetDecimal(first + 2);
        var value = r.NullableDecimal(first + 4) ?? CostRounding.Value(quantity * (r.NullableDecimal(first + 5) ?? 0));
        var basis = r.IsDBNull(first + 3)
            ? (quantity > 0 ? CostBasis.Document : CostBasis.Average)
            : InventoryNames.CostBases.Read(r.GetString(first + 3));
        return new CostedMovement(
            r.GetInt64(first), r.Date(first + 1), quantity, basis, value, r.NullableLong(first + 6), r.NullableDecimal(first + 7) ?? value);
    }
}
