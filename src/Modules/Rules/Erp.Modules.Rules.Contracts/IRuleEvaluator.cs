using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Contracts;

/// <summary>Evalúa los conjuntos publicados del tenant actual. Los borradores no existen para quien la usa.</summary>
public interface IRuleEvaluator
{
    /// <summary>Con la versión que rige ahora. El documento guarda el <see cref="RuleEvaluation.RuleSetId"/> devuelto.</summary>
    /// <param name="code">Conjunto.</param>
    /// <param name="context">Datos del documento.</param>
    /// <param name="date">Fecha contable o fiscal del documento; elige las reglas vigentes, no la versión.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns><see cref="RuleEvaluationErrors.NotPublished"/> si el conjunto no tiene ninguna versión publicada.</returns>
    Task<Result<RuleEvaluation>> EvaluateAsync(string code, RuleContext context, DateOnly date, CancellationToken cancellationToken);

    /// <summary>Con la versión que guardó un documento, para recalcularlo igual aunque se hayan publicado otras.</summary>
    Task<Result<RuleEvaluation>> EvaluateVersionAsync(
        Guid ruleSetId, RuleContext context, DateOnly date, CancellationToken cancellationToken);

    /// <summary>
    /// Una unidad de valor como la lleva la versión: así quien evalúa sabe con qué tasa valorar la que está ligada a una
    /// (<see cref="RuleErrors.ValueUnitRateMissing"/>).
    /// </summary>
    /// <param name="code">Conjunto.</param>
    /// <param name="ruleSetId">Versión; <c>null</c> = la que rige.</param>
    /// <param name="definition">La del conjunto.</param>
    /// <param name="unit">Código de la unidad.</param>
    /// <param name="date">Fecha de evaluación.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    /// <returns><c>null</c> si esa versión no la usa o no tiene valor ese día.</returns>
    Task<Result<ValueUnit?>> FindUnitAsync(
        string code, Guid? ruleSetId, RuleDefinition definition, string unit, DateOnly date, CancellationToken cancellationToken);
}

/// <summary>Errores de <see cref="IRuleEvaluator"/>, además de los de <see cref="RuleErrors"/>. Sus códigos son contrato público.</summary>
public static class RuleEvaluationErrors
{
    public static readonly Error NotPublished =
        Error.NotFound("rules.rule_set.no_published_version", "El conjunto de reglas no tiene una versión publicada.");

    /// <summary>El conjunto se creó con otra definición que la del contexto.</summary>
    public static readonly Error DefinitionMismatch =
        Error.Conflict("rules.rule_set.definition_mismatch", "El conjunto de reglas es de otro tipo.");
}
