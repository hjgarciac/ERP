using Erp.Documents.Taxes;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Application;

/// <summary>Evaluador del motor de documentos sobre las reglas publicadas del tenant.</summary>
internal sealed class DocumentRuleEvaluator(IRuleEvaluator evaluator) : IDocumentRuleEvaluator
{
    public async Task<Result<RuleEvaluation?>> EvaluateAsync(
        string code, RuleContext context, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken)
    {
        var evaluated = pinnedRuleSetId is { } pinned
            ? await evaluator.EvaluateVersionAsync(pinned, context, date, cancellationToken)
            : await evaluator.EvaluateAsync(code, context, date, cancellationToken);
        if (evaluated.IsSuccess)
        {
            return Result.Success<RuleEvaluation?>(evaluated.Value);
        }

        return pinnedRuleSetId is null && evaluated.Error.Code == RuleEvaluationErrors.NotPublished.Code
            ? Result.Success<RuleEvaluation?>(null)
            : Result.Failure<RuleEvaluation?>(evaluated.Error);
    }

    public Task<Result<ValueUnit?>> FindUnitAsync(
        string code, string unit, DateOnly date, Guid? pinnedRuleSetId, CancellationToken cancellationToken) =>
        evaluator.FindUnitAsync(code, pinnedRuleSetId, TaxRules.Definition, unit, date, cancellationToken);
}
