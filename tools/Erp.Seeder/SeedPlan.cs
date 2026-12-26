namespace Erp.Seeder;

/// <summary>Cuánto se genera en un tenant. Con los mismos valores salen siempre los mismos datos.</summary>
public sealed record SeedPlan
{
    /// <summary>Líneas de venta, aproximadas: cada documento tiene de 1 a 7, cuatro en promedio.</summary>
    public int Lines { get; init; } = 2_000_000;

    public int Products { get; init; } = 5_000;

    public int Customers { get; init; } = 2_000;

    /// <summary>Días hacia atrás, hasta hoy, en que se reparten las ventas.</summary>
    public int Days { get; init; } = 730;

    /// <summary>Conexiones que escriben a la vez.</summary>
    public int Parallelism { get; init; } = 4;

    public int Documents => Math.Max(1, Lines / 4);

    public const int Suppliers = 100;

    public const int Salespeople = 20;

    /// <summary>Dos sucursales con dos almacenes cada una.</summary>
    public const int Warehouses = 4;

    public void Validate()
    {
        if (Lines < 1 || Products < 1 || Customers < 1 || Days is < 1 or > 3650 || Parallelism is < 1 or > 32)
        {
            throw new ArgumentException("Líneas, productos y clientes deben ser positivos; días, de 1 a 3650; paralelismo, de 1 a 32.");
        }
    }
}

/// <summary>Lo que se generó.</summary>
public sealed record SeedResult(Guid CompanyId, long Documents, long Lines, long Movements, int SummarizedDays);
