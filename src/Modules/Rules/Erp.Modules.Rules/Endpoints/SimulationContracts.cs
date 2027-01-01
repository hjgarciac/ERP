using System.Text.Json;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules.Evaluation;
using Erp.Rules.Simulation;
using Erp.SharedKernel.Results;
using FluentValidation;

namespace Erp.Modules.Rules.Endpoints;

public sealed record SimulateRequest(IReadOnlyList<SimulationCaseRequest>? Cases);

/// <summary>Documento de ejemplo.</summary>
/// <param name="Name">Para reconocer el caso en la respuesta.</param>
/// <param name="Date">Fecha del documento.</param>
/// <param name="Context">Valor de cada atributo; los que falten cuentan como ausentes.</param>
/// <param name="UnitValues">Valor supuesto de cada unidad ligada a una tasa de cambio, por código.</param>
public sealed record SimulationCaseRequest(
    string? Name, DateOnly? Date, JsonElement? Context, IReadOnlyDictionary<string, decimal>? UnitValues = null);

/// <summary>Los mismos casos con la versión simulada y con la que rige.</summary>
/// <param name="PublishedVersion">Versión con la que se comparó; <c>null</c> si nunca se ha publicado.</param>
public sealed record SimulationResponse(int? PublishedVersion, IReadOnlyList<SimulationCaseResponse> Cases)
{
    internal static SimulationResponse From(SimulationReport report) =>
        new(report.PublishedVersion, [.. report.Cases.Select(SimulationCaseResponse.From)]);
}

/// <summary>Resultado de un caso.</summary>
/// <param name="Changed">Publicar cambiaría este caso.</param>
/// <param name="Reordered">Las reglas comunes se aplican en otro orden.</param>
/// <param name="Draft">Con la versión simulada.</param>
/// <param name="Published">Con la que rige.</param>
public sealed record SimulationCaseResponse(
    string Name,
    DateOnly Date,
    bool Changed,
    bool Reordered,
    EvaluationResponse Draft,
    EvaluationResponse? Published,
    IReadOnlyList<RuleDifferenceResponse> Differences)
{
    internal static SimulationCaseResponse From(SimulationResult result) => new(
        result.Case.Name,
        result.Case.Date,
        result.Changed,
        result.Reordered,
        EvaluationResponse.From(result.Draft),
        result.Published is { } published ? EvaluationResponse.From(published) : null,
        [.. result.Differences.Select(RuleDifferenceResponse.From)]);
}

/// <summary>Evaluación explicada.</summary>
/// <param name="Error">Por qué no se pudo evaluar; <c>null</c> si se pudo.</param>
/// <param name="Rules">Todas las reglas, en orden, con lo que pasó con cada una.</param>
public sealed record EvaluationResponse(EvaluationErrorResponse? Error, IReadOnlyList<EvaluatedRuleResponse> Rules)
{
    internal static EvaluationResponse From(Result<RuleEvaluation> result)
    {
        if (result.IsFailure)
        {
            return new EvaluationResponse(
                new EvaluationErrorResponse(result.Error.Code, result.Error.MessageKey, result.Error.Args), []);
        }

        var outcomes = result.Value.Applied.ToDictionary(r => r.Code, r => r.Outcome, StringComparer.Ordinal);
        return new EvaluationResponse(null, [.. result.Value.Trace.Select(t => new EvaluatedRuleResponse(
            t.Code,
            StatusName(t.Status),
            RuleNames.ToJson(outcomes.GetValueOrDefault(t.Code)),
            t.Condition is null ? null : ConditionTraceResponse.From(t.Condition)))]);
    }

    private static string StatusName(RuleStatus status) => status switch
    {
        RuleStatus.Applied => "applied",
        RuleStatus.OutOfValidity => "out_of_validity",
        RuleStatus.Excluded => "excluded",
        _ => "not_matched",
    };
}

public sealed record EvaluationErrorResponse(string Code, string MessageKey, IReadOnlyDictionary<string, object?>? Args);

/// <summary>Qué pasó con una regla.</summary>
/// <param name="Status"><c>applied</c>, <c>not_matched</c>, <c>out_of_validity</c> o <c>excluded</c>.</param>
/// <param name="Outcome">Resultado, si se aplicó.</param>
/// <param name="Condition">Qué dio su condición, si se llegó a evaluar.</param>
public sealed record EvaluatedRuleResponse(string Code, string Status, JsonElement? Outcome, ConditionTraceResponse? Condition);

/// <summary>Qué dio una condición.</summary>
/// <param name="Path">Dónde está en la condición de la regla.</param>
/// <param name="Children">Condiciones internas evaluadas; las que no hicieron falta no aparecen.</param>
public sealed record ConditionTraceResponse(
    string Path, string Operator, string? Attribute, bool Passed, IReadOnlyList<ConditionTraceResponse> Children)
{
    internal static ConditionTraceResponse From(ConditionTrace trace) =>
        new(trace.Path, trace.Operator, trace.Attribute, trace.Passed, [.. trace.Children.Select(From)]);
}

/// <summary>Regla que cambia de una versión a otra.</summary>
/// <param name="Kind"><c>added</c>, <c>removed</c> o <c>outcome_changed</c>.</param>
/// <param name="Before">Resultado con la versión que rige.</param>
/// <param name="After">Resultado con la simulada.</param>
public sealed record RuleDifferenceResponse(string Kind, string RuleCode, JsonElement? Before, JsonElement? After)
{
    internal static RuleDifferenceResponse From(RuleDifference difference) => new(
        difference.Kind switch
        {
            RuleDifferenceKind.Added => "added",
            RuleDifferenceKind.Removed => "removed",
            _ => "outcome_changed",
        },
        difference.RuleCode,
        RuleNames.ToJson(difference.Before),
        RuleNames.ToJson(difference.After));
}

internal sealed class SimulateRequestValidator : AbstractValidator<SimulateRequest>
{
    public SimulateRequestValidator()
    {
        RuleFor(r => r.Cases).NotEmpty()
            .Must(c => c is null || c.Count <= RuleSimulation.MaxCases)
            .WithErrorCode(RuleSetErrors.TooManyCases.Code);
        RuleForEach(r => r.Cases).NotNull().SetValidator(new SimulationCaseRequestValidator());
    }
}

internal sealed class SimulationCaseRequestValidator : AbstractValidator<SimulationCaseRequest>
{
    public SimulationCaseRequestValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(RuleSetErrors.NameMaxLength);
        RuleFor(c => c.Date).NotNull();
        RuleFor(c => c.Context).NotNull();
    }
}
