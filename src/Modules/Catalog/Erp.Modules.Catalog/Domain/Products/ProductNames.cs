using Erp.Modules.Catalog.Contracts.Products;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Nombres estables de los enumerados en la base y la API.</summary>
internal static class ProductNames
{
    public static string Of(ProductType type) => type switch
    {
        ProductType.Stockable => "stockable",
        ProductType.Service => "service",
        ProductType.Kit => "kit",
        _ => throw new InvalidOperationException($"Tipo de producto desconocido: '{type}'."),
    };

    public static ProductType? FindType(string? name) => name switch
    {
        "stockable" => ProductType.Stockable,
        "service" => ProductType.Service,
        "kit" => ProductType.Kit,
        _ => null,
    };

    public static ProductType ReadType(string name) =>
        FindType(name) ?? throw new InvalidOperationException($"Tipo de producto desconocido: '{name}'.");

    public static string Of(CostingMethod method) => method switch
    {
        CostingMethod.Average => "average",
        CostingMethod.Fifo => "fifo",
        _ => throw new InvalidOperationException($"Método de costeo desconocido: '{method}'."),
    };

    public static CostingMethod? FindCosting(string? name) => name switch
    {
        "average" => CostingMethod.Average,
        "fifo" => CostingMethod.Fifo,
        _ => null,
    };

    public static CostingMethod ReadCosting(string name) =>
        FindCosting(name) ?? throw new InvalidOperationException($"Método de costeo desconocido: '{name}'.");
}
