using System.Runtime.CompilerServices;
using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Parties.Contracts;

namespace Erp.Modules.Reports.Application;

internal enum NameKind
{
    None = 0,
    Product = 1,
    Party = 2,
    Warehouse = 3,
}

/// <param name="Code">SKU, identificación del tercero o código del almacén.</param>
/// <param name="Unit">Unidad base, si es un producto.</param>
internal sealed record ReportName(string Code, string Name, string? Unit = null);

/// <summary>Nombres de las filas, pedidos por lotes a los módulos dueños.</summary>
internal sealed class ReportNames(ICatalogProductsApi catalog, IPartiesApi parties, IOrganizationDirectory organization)
{
    private const int BatchSize = 500;

    /// <summary>Los que ya no existen, o el id vacío, no vienen.</summary>
    public async Task<IReadOnlyDictionary<Guid, ReportName>> FindAsync(NameKind kind, IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Where(id => id != Guid.Empty).Distinct().ToList();
        if (kind == NameKind.None || wanted.Count == 0)
        {
            return new Dictionary<Guid, ReportName>();
        }

        return kind switch
        {
            NameKind.Product => (await catalog.FindManyAsync(wanted, cancellationToken))
                .ToDictionary(p => p.Key, p => new ReportName(p.Value.Sku, p.Value.Name, p.Value.BaseUnit)),
            NameKind.Party => (await parties.GetNamesAsync(wanted, cancellationToken))
                .ToDictionary(p => p.Key, p => new ReportName(p.Value.Identification.Number, p.Value.DisplayName)),
            _ => (await organization.FindWarehousesAsync(wanted, cancellationToken))
                .ToDictionary(w => w.Key, w => new ReportName(w.Value.Code, w.Value.Name)),
        };
    }

    /// <summary>Cada fila con su nombre, sin juntar todo el reporte en memoria.</summary>
    public async IAsyncEnumerable<(T Row, ReportName? Name)> StreamAsync<T>(
        NameKind kind, IAsyncEnumerable<T> rows, Func<T, Guid> id, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var batch in rows.Chunk(BatchSize).WithCancellation(cancellationToken))
        {
            var names = await FindAsync(kind, batch.Select(id), cancellationToken);
            foreach (var row in batch)
            {
                yield return (row, names.GetValueOrDefault(id(row)));
            }
        }
    }
}
