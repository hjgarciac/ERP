using Erp.Rules;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Rules.Contracts;

public static class RuleDefinitionServiceCollectionExtensions
{
    /// <summary>
    /// Declara los tipos de conjuntos de reglas de un módulo, para poder crearlos y editarlos; todas las claves deben
    /// empezar por <c>{moduleName}.</c>.
    /// </summary>
    public static IServiceCollection AddRuleDefinitions(
        this IServiceCollection services, string moduleName, params RuleDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!definition.Key.StartsWith(moduleName + ".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar la definición de reglas '{definition.Key}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        return services;
    }
}
