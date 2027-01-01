using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Rules;
using Erp.Rules.Evaluation;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Rules.Domain.RuleSets;

public enum RuleSetStatus
{
    Draft = 1,
    Published = 2,
}

/// <summary>
/// Una versión de un conjunto de reglas. El borrador se edita; al publicarla queda inmutable (también la base lo impide) y
/// rige la última publicada. Las anteriores se conservan para recalcular los documentos que las usaron.
/// </summary>
public sealed partial class RuleSet : TenantOwnedAggregateRoot<Guid>
{
    private readonly List<RuleSetRule> _rules = [];

    private RuleSet(Guid id, string code, int version, string name, string definitionKey)
        : base(id)
    {
        Code = code;
        Version = version;
        Name = name;
        DefinitionKey = definitionKey;
    }

    /// <summary>El mismo en todas las versiones.</summary>
    public string Code { get; private set; }

    public int Version { get; private set; }

    public string Name { get; private set; }

    /// <summary>Clave de la <see cref="RuleDefinition"/>.</summary>
    public string DefinitionKey { get; private set; }

    public RuleSetStatus Status { get; private set; } = RuleSetStatus.Draft;

    public DateTimeOffset? PublishedAt { get; private set; }

    public Guid? PublishedBy { get; private set; }

    public string? PublishReason { get; private set; }

    /// <summary>JSON con los valores, al publicar, de las unidades que usan sus reglas (ADR-0014).</summary>
    public string? FrozenUnits { get; private set; }

    public IReadOnlyCollection<RuleSetRule> Rules => _rules;

    /// <summary>Primer borrador de un conjunto nuevo.</summary>
    public static Result<RuleSet> Create(string code, string name, RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (code is not { Length: <= RuleSetErrors.CodeMaxLength } || !CodePattern().IsMatch(code))
        {
            return Result.Failure<RuleSet>(RuleSetErrors.CodeInvalid);
        }

        return NormalizeName(name) is { } valid
            ? Result.Success(new RuleSet(Guid.CreateVersion7(), code, 1, valid, definition.Key))
            : Result.Failure<RuleSet>(RuleSetErrors.NameInvalid);
    }

    /// <summary>Borrador de la versión siguiente, con las mismas reglas.</summary>
    public Result<RuleSet> NewDraft()
    {
        if (Status != RuleSetStatus.Published)
        {
            return Result.Failure<RuleSet>(RuleSetErrors.NotPublished);
        }

        var draft = new RuleSet(Guid.CreateVersion7(), Code, Version + 1, Name, DefinitionKey);
        draft._rules.AddRange(_rules.Select(r => r.CopyTo(draft.Id)));
        return Result.Success(draft);
    }

    public Result Rename(string name)
    {
        if (Status != RuleSetStatus.Draft)
        {
            return Result.Failure(RuleSetErrors.Immutable);
        }

        if (NormalizeName(name) is not { } valid)
        {
            return Result.Failure(RuleSetErrors.NameInvalid);
        }

        Name = valid;
        return Result.Success();
    }

    /// <summary>Añade una regla, o reemplaza la que se indique.</summary>
    /// <param name="ruleId">Regla a reemplazar; <c>null</c> = nueva.</param>
    /// <param name="rule">Contenido.</param>
    /// <param name="description">Explicación para quien la edita.</param>
    /// <param name="definition">La de <see cref="DefinitionKey"/>.</param>
    /// <param name="units">Unidades de valor del tenant: las que use la regla deben existir.</param>
    public Result<RuleSetRule> SaveRule(
        Guid? ruleId, Rule rule, string? description, RuleDefinition definition, ValueUnitTable units)
    {
        ArgumentNullException.ThrowIfNull(rule);
        EnsureDefinition(definition);
        if (Status != RuleSetStatus.Draft)
        {
            return Result.Failure<RuleSetRule>(RuleSetErrors.Immutable);
        }

        var existing = _rules.Find(r => r.Id == ruleId);
        if (ruleId is not null && existing is null)
        {
            return Result.Failure<RuleSetRule>(RuleSetErrors.RuleNotFound);
        }

        var text = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (text?.Length > RuleSetErrors.DescriptionMaxLength)
        {
            return Result.Failure<RuleSetRule>(RuleSetErrors.DescriptionTooLong);
        }

        if (rule.Code is not { Length: <= RuleSetErrors.CodeMaxLength } || _rules.Exists(r => r != existing && r.Code == rule.Code))
        {
            return Result.Failure<RuleSetRule>(RuleErrors.RuleCodeInvalid.With("rule", rule.Code));
        }

        // Solo se comprueba esta: si otra dejó de ser válida, hay que poder corregirlas de una en una.
        var compiled = CompiledRuleSet.Compile(new RuleSetVersion(Id, Code, Version, definition, [rule], units));
        if (compiled.IsFailure)
        {
            return Result.Failure<RuleSetRule>(compiled.Error);
        }

        if (existing is null)
        {
            existing = new RuleSetRule(Guid.CreateVersion7(), Id);
            _rules.Add(existing);
        }

        existing.Set(rule, text);
        return Result.Success(existing);
    }

    public Result RemoveRule(Guid ruleId)
    {
        if (Status != RuleSetStatus.Draft)
        {
            return Result.Failure(RuleSetErrors.Immutable);
        }

        return _rules.RemoveAll(r => r.Id == ruleId) > 0 ? Result.Success() : Result.Failure(RuleSetErrors.RuleNotFound);
    }

    /// <summary>Publica el borrador si todas sus reglas son válidas, y congela los valores de las unidades que usan.</summary>
    /// <param name="reason">Por qué cambian las reglas.</param>
    /// <param name="publishedBy">Quién publica.</param>
    /// <param name="definition">La de <see cref="DefinitionKey"/>.</param>
    /// <param name="units">Unidades de valor del tenant en este momento.</param>
    /// <param name="now">Ahora.</param>
    public Result Publish(
        string reason, Guid publishedBy, RuleDefinition definition, IReadOnlyCollection<ValueUnit> units, DateTimeOffset now)
    {
        EnsureDefinition(definition);
        ArgumentNullException.ThrowIfNull(units);
        if (Status != RuleSetStatus.Draft)
        {
            return Result.Failure(RuleSetErrors.Immutable);
        }

        var text = reason?.Trim();
        if (text is not { Length: > 0 and <= RuleSetErrors.ReasonMaxLength })
        {
            return Result.Failure(RuleSetErrors.ReasonInvalid);
        }

        if (_rules.Count == 0)
        {
            return Result.Failure(RuleSetErrors.Empty);
        }

        var rules = ReadRules(definition);
        if (rules.IsFailure)
        {
            return rules;
        }

        var frozen = UnitsUsedBy(rules.Value, definition, units);
        var table = ValueUnitTable.Create(frozen);
        if (table.IsFailure)
        {
            return table;
        }

        var compiled = CompiledRuleSet.Compile(new RuleSetVersion(Id, Code, Version, definition, rules.Value, table.Value));
        if (compiled.IsFailure)
        {
            return compiled;
        }

        Status = RuleSetStatus.Published;
        PublishedAt = now;
        PublishedBy = publishedBy;
        PublishReason = text;
        FrozenUnits = JsonSerializer.Serialize(frozen);
        return Result.Success();
    }

    /// <summary>Lo que evalúa el motor.</summary>
    /// <param name="definition">La de <see cref="DefinitionKey"/>.</param>
    /// <param name="currentUnits">Unidades del tenant: solo las usa un borrador; una versión publicada lleva las suyas.</param>
    public Result<RuleSetVersion> ToVersion(RuleDefinition definition, IReadOnlyCollection<ValueUnit> currentUnits)
    {
        EnsureDefinition(definition);
        var rules = ReadRules(definition);
        if (rules.IsFailure)
        {
            return Result.Failure<RuleSetVersion>(rules.Error);
        }

        var units = ValueUnitTable.Create(FrozenUnits is null ? currentUnits : JsonSerializer.Deserialize<List<ValueUnit>>(FrozenUnits)!);
        return units.IsSuccess
            ? Result.Success(new RuleSetVersion(Id, Code, Version, definition, rules.Value, units.Value))
            : Result.Failure<RuleSetVersion>(units.Error);
    }

    private Result<IReadOnlyList<Rule>> ReadRules(RuleDefinition definition)
    {
        var rules = new List<Rule>(_rules.Count);
        foreach (var stored in _rules)
        {
            var rule = stored.ToRule(definition);
            if (rule.IsFailure)
            {
                return Result.Failure<IReadOnlyList<Rule>>(rule.Error.With("rule", stored.Code));
            }

            rules.Add(rule.Value);
        }

        return Result.Success<IReadOnlyList<Rule>>(rules);
    }

    private void EnsureDefinition(RuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition.Key != DefinitionKey)
        {
            throw new ArgumentException($"El conjunto '{Code}' es de tipo '{DefinitionKey}', no '{definition.Key}'.", nameof(definition));
        }
    }

    private static string? NormalizeName(string? name) =>
        name?.Trim() is { Length: > 0 and <= RuleSetErrors.NameMaxLength } valid ? valid : null;

    [GeneratedRegex(@"^[a-z][a-z0-9_]*([.-][a-z0-9_]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    /// <summary>Esta versión ya tiene congelados esos valores en las unidades que usan sus reglas.</summary>
    public bool HasFrozen(RuleDefinition definition, IReadOnlyCollection<ValueUnit> units)
    {
        var rules = ReadRules(definition);
        return rules.IsSuccess && FrozenUnits is not null &&
            JsonSerializer.Deserialize<List<ValueUnit>>(FrozenUnits)!.SequenceEqual(UnitsUsedBy(rules.Value, definition, units));
    }

    private static List<ValueUnit> UnitsUsedBy(
        IReadOnlyList<Rule> rules, RuleDefinition definition, IReadOnlyCollection<ValueUnit> units)
    {
        var used = rules.SelectMany(r => r.ReferencedUnits(definition)).ToHashSet(StringComparer.Ordinal);
        return [.. units.Where(u => used.Contains(u.Code)).OrderBy(u => u.Code, StringComparer.Ordinal).ThenBy(u => u.ValidFrom)];
    }
}
