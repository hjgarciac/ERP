using Erp.Modules.Catalog.Contracts.Products;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Inventory.Application;

/// <summary>Tipo de reglas con el que cada tenant decide dónde se puede despachar sin existencias.</summary>
internal static class NegativeStockRules
{
    /// <summary>Código del conjunto que se consulta.</summary>
    public const string RuleSetCode = "negative_stock";

    public const string CompanyTaxId = "company.tax_id";
    public const string BranchCode = "branch.code";
    public const string WarehouseCode = "warehouse.code";
    public const string ProductSku = "product.sku";

    public const string Allowed = "allowed";

    public static readonly RuleDefinition Definition = new(
        "inventory.negative_stock",
        [
            new RuleField(CompanyTaxId, RuleValueKind.Text),
            new RuleField(BranchCode, RuleValueKind.Text),
            new RuleField(WarehouseCode, RuleValueKind.Text),
            new RuleField(ProductSku, RuleValueKind.Text),
        ],
        [new RuleField(Allowed, RuleValueKind.Boolean) { Required = true }]);
}

/// <param name="RuleSetId"><c>null</c> si lo decidió el almacén.</param>
internal sealed record NegativeStockDecision(bool IsAllowed, Guid? RuleSetId);

/// <summary>Si se puede despachar más de lo que hay: lo que digan las reglas o, si ninguna aplica, la casilla del almacén.</summary>
internal sealed class NegativeStockPolicy(IRuleEvaluator rules)
{
    public async Task<Result<NegativeStockDecision>> DecideAsync(
        ProductDto product, WarehouseDto warehouse, DateOnly date, CancellationToken cancellationToken)
    {
        // Un lote o una serie que no existe no se puede despachar: ninguna regla lo cambia.
        if (product.TracksLots || product.TracksSerials)
        {
            return Result.Success(new NegativeStockDecision(false, null));
        }

        var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            [NegativeStockRules.BranchCode] = RuleValue.From(warehouse.BranchCode),
            [NegativeStockRules.WarehouseCode] = RuleValue.From(warehouse.Code),
            [NegativeStockRules.ProductSku] = RuleValue.From(product.Sku),
        };
        if (warehouse.CompanyTaxId is { } taxId)
        {
            values[NegativeStockRules.CompanyTaxId] = RuleValue.From(taxId);
        }

        var context = RuleContext.Create(NegativeStockRules.Definition, values);
        if (context.IsFailure)
        {
            return Result.Failure<NegativeStockDecision>(context.Error);
        }

        var evaluated = await rules.EvaluateAsync(NegativeStockRules.RuleSetCode, context.Value, date, cancellationToken);
        if (evaluated.IsFailure && evaluated.Error.Code != RuleEvaluationErrors.NotPublished.Code)
        {
            return Result.Failure<NegativeStockDecision>(evaluated.Error);
        }

        // Si se aplican varias decide la de mayor prioridad, que va primero.
        return Result.Success(evaluated.IsSuccess && evaluated.Value.Applied is [var rule, ..]
            ? new NegativeStockDecision(rule.Outcome[NegativeStockRules.Allowed].Boolean, evaluated.Value.RuleSetId)
            : new NegativeStockDecision(warehouse.AllowsNegativeStock, null));
    }
}
