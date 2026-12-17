using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Existencias disponibles en una ubicación y un lote.</summary>
internal sealed record StockBatch(Guid? LocationId, Guid? LotId, string? LotNumber, DateOnly? ExpiresOn, decimal Available);

/// <summary>Lo primero que vence es lo primero que sale.</summary>
internal static class Fefo
{
    /// <summary>Un lote sirve hasta el día en que vence, inclusive.</summary>
    public static bool IsExpired(DateOnly? expiresOn, DateOnly on) => expiresOn < on;

    /// <summary>Reparte la cantidad: antes lo que vence antes, y lo que no vence al final. Lo vencido no se sugiere.</summary>
    /// <returns>De dónde tomarla y lo que falta.</returns>
    public static (IReadOnlyList<StockAllocation> Allocations, decimal Missing) Allocate(
        IEnumerable<StockBatch> batches, decimal quantity, DateOnly today)
    {
        var allocations = new List<StockAllocation>();
        var missing = quantity;

        // Con el mismo vencimiento, primero el lote más antiguo (UUID v7).
        foreach (var batch in batches
                     .Where(b => b.Available > 0 && !IsExpired(b.ExpiresOn, today))
                     .OrderBy(b => b.ExpiresOn ?? DateOnly.MaxValue).ThenBy(b => b.LotId).ThenBy(b => b.LocationId))
        {
            if (missing == 0)
            {
                break;
            }

            var taken = Math.Min(missing, batch.Available);
            allocations.Add(new StockAllocation(batch.LocationId, batch.LotNumber, batch.ExpiresOn, taken));
            missing -= taken;
        }

        return (allocations, missing);
    }
}
