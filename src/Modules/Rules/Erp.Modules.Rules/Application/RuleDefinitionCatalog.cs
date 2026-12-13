using System.Diagnostics.CodeAnalysis;
using Erp.Rules;

namespace Erp.Modules.Rules.Application;

/// <summary>Definiciones declaradas por todos los módulos. Falla si dos usan la misma clave.</summary>
internal sealed class RuleDefinitionCatalog(IEnumerable<RuleDefinition> definitions)
{
    private readonly Dictionary<string, RuleDefinition> _byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public IReadOnlyCollection<RuleDefinition> All => _byKey.Values;

    public bool TryGet(string key, [NotNullWhen(true)] out RuleDefinition? definition) => _byKey.TryGetValue(key, out definition);
}
