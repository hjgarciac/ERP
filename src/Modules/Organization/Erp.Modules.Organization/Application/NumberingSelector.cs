using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Application;

/// <summary>Tipo de reglas con el que cada tenant decide qué serie usa cada documento.</summary>
internal static class NumberingRules
{
    /// <summary>Código del conjunto que se consulta.</summary>
    public const string RuleSetCode = "numbering";

    public const string DocumentType = "document.type";
    public const string BranchCode = "branch.code";
    public const string CompanyTaxId = "company.tax_id";
    public const string PointOfSale = "point_of_sale";

    /// <summary>Código de la serie, dentro de la sucursal.</summary>
    public const string Series = "series";

    public static readonly RuleDefinition Definition = new(
        "organization.numbering",
        [
            new RuleField(DocumentType, RuleValueKind.Text),
            new RuleField(BranchCode, RuleValueKind.Text),
            new RuleField(CompanyTaxId, RuleValueKind.Text),
            new RuleField(PointOfSale, RuleValueKind.Text),
        ],
        [new RuleField(Series, RuleValueKind.Text) { Required = true }]);
}

/// <summary>Elige la serie de un documento: la que digan las reglas o, si ninguna aplica, la única vigente.</summary>
internal sealed class NumberingSelector(
    IStructureRepository structure, INumberingSeriesRepository series, DocumentTypeCatalog documentTypes, IRuleEvaluator rules)
{
    public async Task<Result<NumberingSelection>> SelectAsync(NumberingRequest request, CancellationToken cancellationToken)
    {
        if (!documentTypes.Contains(request.DocumentType))
        {
            return Result.Failure<NumberingSelection>(NumberingErrors.DocumentTypeUnknown);
        }

        if (await structure.FindBranchAsync(request.BranchId, cancellationToken) is not { } branch)
        {
            return Result.Failure<NumberingSelection>(NumberingErrors.BranchNotFound);
        }

        var today = (await series.GetTodayAsync([branch.Id], cancellationToken))[branch.Id];
        var candidates = await series.ListAsync(branch.Id, request.DocumentType, cancellationToken);
        var evaluated = await EvaluateAsync(request, branch, today, cancellationToken);
        if (evaluated.IsFailure)
        {
            return Result.Failure<NumberingSelection>(evaluated.Error);
        }

        return evaluated.Value is { } choice
            ? ByRule(candidates, choice.Series, choice.RuleSetId, today)
            : OnlyOne(candidates, request.DocumentType, branch, today);
    }

    private static Result<NumberingSelection> ByRule(IReadOnlyList<NumberingSeries> candidates, string code, Guid ruleSetId, DateOnly today)
    {
        if (candidates.FirstOrDefault(s => s.Code == StructureRules.NormalizeCode(code)) is not { } chosen)
        {
            return Result.Failure<NumberingSelection>(NumberingErrors.RuleSeriesNotFound.With("series", code));
        }

        // No se prueba con otra: la regla pidió esta, y numerar con una equivocada no tiene arreglo.
        return chosen.Unavailability(today) is { } error
            ? Result.Failure<NumberingSelection>(error)
            : Result.Success(new NumberingSelection(chosen.Id, chosen.Code, ruleSetId));
    }

    private static Result<NumberingSelection> OnlyOne(
        IReadOnlyList<NumberingSeries> candidates, string documentType, Branch branch, DateOnly today)
    {
        var usable = candidates.Where(s => s.Unavailability(today) is null).ToList();
        if (usable.Count == 1)
        {
            return Result.Success(new NumberingSelection(usable[0].Id, usable[0].Code, null));
        }

        if (usable.Count > 1)
        {
            return Result.Failure<NumberingSelection>(NumberingErrors.Ambiguous);
        }

        // Con una sola activa, se dice qué le pasa: «venció» ayuda más que «no hay serie».
        var active = candidates.Where(s => s.IsActive).ToList();
        return Result.Failure<NumberingSelection>(active.Count == 1
            ? active[0].Unavailability(today)!
            : NumberingErrors.NotConfigured
                .With("documentType", documentType).With("branchCode", branch.Code).With("branchName", branch.Name));
    }

    private async Task<Result<(string Series, Guid RuleSetId)?>> EvaluateAsync(
        NumberingRequest request, Branch branch, DateOnly today, CancellationToken cancellationToken)
    {
        var company = await structure.FindCompanyAsync(branch.CompanyId, cancellationToken);
        var values = new Dictionary<string, RuleValue>(StringComparer.Ordinal)
        {
            [NumberingRules.DocumentType] = RuleValue.From(request.DocumentType),
            [NumberingRules.BranchCode] = RuleValue.From(branch.Code),
        };
        if (company?.TaxId is { } taxId)
        {
            values[NumberingRules.CompanyTaxId] = RuleValue.From(taxId);
        }

        if (!string.IsNullOrWhiteSpace(request.PointOfSale))
        {
            values[NumberingRules.PointOfSale] = RuleValue.From(request.PointOfSale);
        }

        var context = RuleContext.Create(NumberingRules.Definition, values);
        if (context.IsFailure)
        {
            return Result.Failure<(string, Guid)?>(context.Error);
        }

        var evaluated = await rules.EvaluateAsync(NumberingRules.RuleSetCode, context.Value, today, cancellationToken);
        if (evaluated.IsFailure)
        {
            return evaluated.Error.Code == RuleEvaluationErrors.NotPublished.Code
                ? Result.Success<(string, Guid)?>(null)
                : Result.Failure<(string, Guid)?>(evaluated.Error);
        }

        // Si se aplican varias decide la de mayor prioridad, que va primero.
        return Result.Success<(string, Guid)?>(
            evaluated.Value.Applied is [var rule, ..] ? (rule.Outcome[NumberingRules.Series].Text, evaluated.Value.RuleSetId) : null);
    }
}
