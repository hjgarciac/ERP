using System.Text.Json;
using System.Text.Json.Nodes;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Rules;
using Erp.Rules.Conditions;
using FluentValidation;

namespace Erp.Modules.Rules.Endpoints;

public sealed record RuleDefinitionListResponse(IReadOnlyList<RuleDefinitionResponse> Items);

/// <summary>Tipo de conjunto: con qué datos se escriben las condiciones y qué resultado da cada regla.</summary>
/// <param name="Key"><c>modulo.nombre</c>.</param>
public sealed record RuleDefinitionResponse(
    string Key, IReadOnlyList<RuleFieldResponse> Attributes, IReadOnlyList<RuleFieldResponse> Outcome)
{
    internal static RuleDefinitionResponse From(RuleDefinition definition) => new(
        definition.Key,
        [.. definition.Attributes.Select(RuleFieldResponse.From)],
        [.. definition.Outcome.Select(RuleFieldResponse.From)]);
}

/// <summary>Atributo de las condiciones o campo del resultado.</summary>
/// <param name="Kind"><c>text</c>, <c>number</c>, <c>boolean</c> o <c>date</c>.</param>
/// <param name="Required">En el resultado: toda regla debe traerlo.</param>
/// <param name="Options">Únicos textos admitidos; vacío = cualquiera.</param>
/// <param name="UnitField">En el resultado: campo que dice en qué unidad de valor está este importe; <c>null</c> = no admite unidad.</param>
public sealed record RuleFieldResponse(string Key, string Kind, bool Required, IReadOnlyList<string> Options, string? UnitField)
{
    internal static RuleFieldResponse From(RuleField field) => new(field.Key, RuleNames.Of(field.Kind), field.Required, field.Options, field.UnitField);
}

/// <summary>Conjunto en la lista, con su última versión.</summary>
/// <param name="LatestVersionId">El borrador, si lo hay; si no, la versión que rige.</param>
/// <param name="PublishedVersion">Número de la que rige; <c>null</c> si nunca se ha publicado.</param>
/// <param name="DraftVersion">Número del borrador; <c>null</c> si no hay.</param>
public sealed record RuleSetSummaryResponse(
    string Code, string Name, string DefinitionKey, Guid LatestVersionId, int? PublishedVersion, int? DraftVersion)
{
    internal static RuleSetSummaryResponse From(RuleSet latest)
    {
        // Las versiones son consecutivas: antes de un borrador solo está la que rige.
        var isDraft = latest.Status == RuleSetStatus.Draft;
        var published = isDraft ? latest.Version - 1 : latest.Version;
        return new RuleSetSummaryResponse(
            latest.Code, latest.Name, latest.DefinitionKey, latest.Id, published == 0 ? null : published, isDraft ? latest.Version : null);
    }
}

/// <summary>Versión en el historial de un conjunto.</summary>
/// <param name="Status"><c>draft</c> o <c>published</c>.</param>
/// <param name="PublishedBy">Nombre de quien la publicó, si sigue registrado.</param>
public sealed record RuleSetVersionSummaryResponse(
    Guid Id, int Version, string Name, string Status, DateTimeOffset? PublishedAt, string? PublishedBy, string? PublishReason);

/// <summary>Versión con sus reglas, en el orden en que se evalúan.</summary>
/// <param name="Status"><c>draft</c> o <c>published</c>; solo se edita un borrador.</param>
/// <param name="PublishedBy">Nombre de quien la publicó, si sigue registrado.</param>
/// <param name="RowVersion">Se devuelve en cada escritura, para detectar cambios simultáneos.</param>
public sealed record RuleSetVersionResponse(
    Guid Id,
    string Code,
    int Version,
    string Name,
    string DefinitionKey,
    string Status,
    DateTimeOffset? PublishedAt,
    string? PublishedBy,
    string? PublishReason,
    IReadOnlyList<RuleResponse> Rules,
    uint RowVersion);

/// <summary>Regla guardada.</summary>
/// <param name="Combination"><c>cumulative</c> o <c>exclusive</c> (se aplica y detiene la evaluación).</param>
/// <param name="ValidTo">Último día, incluido; <c>null</c> = sin fin.</param>
/// <param name="Condition">Condición en JSON; <c>null</c> = se cumple siempre. Sus números van como texto, sin perder decimales.</param>
/// <param name="Outcome">Campos del resultado; los números, también como texto.</param>
public sealed record RuleResponse(
    Guid Id,
    string Code,
    string? Description,
    int Priority,
    string Combination,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    JsonElement? Condition,
    JsonElement Outcome)
{
    internal static RuleResponse From(RuleSetRule rule) => new(
        rule.Id,
        rule.Code,
        rule.Description,
        rule.Priority,
        RuleNames.Of(rule.Combination),
        rule.ValidFrom,
        rule.ValidTo,
        rule.Condition is null ? null : RuleNames.ExactNumbers(rule.Condition),
        RuleNames.ExactNumbers(rule.Outcome));
}

public sealed record CreateRuleSetRequest(string? Code, string? Name, string? DefinitionKey);

public sealed record RenameRuleSetRequest(string? Name, uint? RowVersion);

/// <summary>Contenido completo de una regla.</summary>
/// <param name="Priority">Se evalúan de menor a mayor.</param>
/// <param name="Combination"><c>cumulative</c> o <c>exclusive</c>.</param>
/// <param name="Condition">Solo atributos de la definición; <c>null</c> = se cumple siempre.</param>
/// <param name="RowVersion">La del conjunto.</param>
public sealed record SaveRuleRequest(
    string? Code,
    string? Description,
    int? Priority,
    string? Combination,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    JsonElement? Condition,
    JsonElement? Outcome,
    uint? RowVersion)
{
    internal RuleInput ToInput() => new(
        Code!, Description, Priority!.Value, RuleNames.TryParse(Combination)!.Value, ValidFrom!.Value, ValidTo, Condition, Outcome!.Value);
}

/// <summary>Publicación de un borrador.</summary>
/// <param name="Reason">Por qué cambian las reglas; queda en el historial.</param>
public sealed record PublishRuleSetRequest(string? Reason, uint? RowVersion);

/// <summary>Nombres de los valores fijos en la API.</summary>
internal static class RuleNames
{
    public const string Cumulative = "cumulative";
    public const string Exclusive = "exclusive";

    public static string Of(RuleSetStatus status) => status == RuleSetStatus.Published ? "published" : "draft";

    public static string Of(RuleCombination combination) => combination == RuleCombination.Exclusive ? Exclusive : Cumulative;

    public static RuleCombination? TryParse(string? combination) => combination switch
    {
        Cumulative => RuleCombination.Cumulative,
        Exclusive => RuleCombination.Exclusive,
        _ => null,
    };

    public static string Of(RuleValueKind kind) => kind switch
    {
        RuleValueKind.Number => "number",
        RuleValueKind.Boolean => "boolean",
        RuleValueKind.Date => "date",
        _ => "text",
    };

    public static JsonElement? ToJson(IReadOnlyDictionary<string, RuleValue>? outcome) =>
        outcome is null
            ? null
            : ExactNumbers(new JsonObject(
                outcome.Select(v => KeyValuePair.Create<string, JsonNode?>(v.Key, RuleConditionJson.WriteValue(v.Value)))).ToJsonString());

    /// <summary>
    /// Los números, como texto: un navegador los redondearía, y guardar la regla de nuevo los cambiaría. El motor los lee igual.
    /// </summary>
    public static JsonElement ExactNumbers(string json)
    {
        using var document = JsonDocument.Parse(json);
        return JsonSerializer.SerializeToElement(Convert(document.RootElement));

        static JsonNode? Convert(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.Object => new JsonObject(element.EnumerateObject().Select(p => KeyValuePair.Create(p.Name, Convert(p.Value)))),
            JsonValueKind.Array => new JsonArray([.. element.EnumerateArray().Select(Convert)]),
            JsonValueKind.Number => JsonValue.Create(element.GetRawText()),
            _ => JsonValue.Create(element.Clone()),
        };
    }
}

/// <summary>Arma la respuesta de una versión, con el nombre de quien la publicó.</summary>
internal sealed class RuleSetResponses(IRuleSetRepository ruleSets, IIdentityUsersApi users)
{
    public async Task<RuleSetVersionResponse> CreateAsync(RuleSet ruleSet, CancellationToken cancellationToken)
    {
        var publishedBy = ruleSet.PublishedBy is { } user
            ? (await users.GetDisplayNamesAsync([user], cancellationToken)).GetValueOrDefault(user)
            : null;
        return new RuleSetVersionResponse(
            ruleSet.Id,
            ruleSet.Code,
            ruleSet.Version,
            ruleSet.Name,
            ruleSet.DefinitionKey,
            RuleNames.Of(ruleSet.Status),
            ruleSet.PublishedAt,
            publishedBy,
            ruleSet.PublishReason,
            [.. ruleSet.Rules.OrderBy(r => r.Priority).ThenBy(r => r.Code, StringComparer.Ordinal).Select(RuleResponse.From)],
            ruleSets.GetRowVersion(ruleSet));
    }
}

internal sealed class CreateRuleSetRequestValidator : AbstractValidator<CreateRuleSetRequest>
{
    public CreateRuleSetRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(RuleSetErrors.CodeMaxLength);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(RuleSetErrors.NameMaxLength);
        RuleFor(r => r.DefinitionKey).NotEmpty();
    }
}

internal sealed class RenameRuleSetRequestValidator : AbstractValidator<RenameRuleSetRequest>
{
    public RenameRuleSetRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(RuleSetErrors.NameMaxLength);
        RuleFor(r => r.RowVersion).NotNull();
    }
}

internal sealed class SaveRuleRequestValidator : AbstractValidator<SaveRuleRequest>
{
    public SaveRuleRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(RuleSetErrors.CodeMaxLength);
        RuleFor(r => r.Description).MaximumLength(RuleSetErrors.DescriptionMaxLength);
        RuleFor(r => r.Priority).NotNull();
        RuleFor(r => r.Combination).Must(c => RuleNames.TryParse(c) is not null).WithErrorCode("validation.invalid");
        RuleFor(r => r.ValidFrom).NotNull();
        RuleFor(r => r.Outcome).NotNull();
        RuleFor(r => r.RowVersion).NotNull();
    }
}

internal sealed class PublishRuleSetRequestValidator : AbstractValidator<PublishRuleSetRequest>
{
    public PublishRuleSetRequestValidator()
    {
        RuleFor(r => r.Reason).NotEmpty().MaximumLength(RuleSetErrors.ReasonMaxLength);
        RuleFor(r => r.RowVersion).NotNull();
    }
}
