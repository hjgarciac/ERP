using System.Text.Json;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Contracts;

/// <summary>Regla que trae un paquete de localización, aún sin validar.</summary>
/// <param name="Condition">JSON de condición; <c>null</c> = siempre.</param>
/// <param name="Outcome">JSON con los campos del resultado.</param>
public sealed record SeededRule(
    string Code,
    string? Description,
    int Priority,
    RuleCombination Combination,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    JsonElement? Condition,
    JsonElement Outcome);

/// <summary>Conjunto de reglas y unidades de valor que se quieren dejar publicados.</summary>
/// <param name="Code">Conjunto.</param>
/// <param name="Name">Nombre visible si hay que crearlo.</param>
/// <param name="DefinitionKey">Tipo de reglas.</param>
/// <param name="Rules">Todas las que debe tener, no solo las que cambian.</param>
/// <param name="PreviousRules">
/// Las que se sembraron la última vez: una regla que ya no coincide con ellas la cambió el tenant y no se toca.
/// </param>
/// <param name="Units">Todas las unidades de valor.</param>
/// <param name="PreviousUnits">Las que se sembraron la última vez.</param>
/// <param name="Reason">Motivo de la publicación; queda en la versión y en la auditoría.</param>
public sealed record RuleSeedRequest(
    string Code,
    string Name,
    string DefinitionKey,
    IReadOnlyList<SeededRule> Rules,
    IReadOnlyList<SeededRule> PreviousRules,
    IReadOnlyList<ValueUnit> Units,
    IReadOnlyList<ValueUnit> PreviousUnits,
    string Reason);

public enum RuleSeedOutcome
{
    /// <summary>Ya estaba publicado así.</summary>
    Unchanged = 1,

    /// <summary>Se publicó una versión nueva.</summary>
    Published = 2,

    /// <summary>El tenant tiene un borrador abierto: no se le mezcla nada. Hay que publicarlo o descartarlo y repetir.</summary>
    DraftOpen = 3,
}

/// <param name="Kept">Reglas y unidades que el tenant cambió y se dejaron como estaban.</param>
public sealed record RuleSeedResult(RuleSeedOutcome Outcome, IReadOnlyList<string> Kept);

/// <summary>
/// Publica en el tenant actual las reglas de un paquete de localización. Repetirlo no cambia nada; las versiones ya
/// publicadas nunca se tocan. Es para el migrador y el worker: no comprueba permisos.
/// </summary>
public interface IRuleSeeder
{
    Task<Result<RuleSeedResult>> SeedAsync(RuleSeedRequest request, CancellationToken cancellationToken);
}
