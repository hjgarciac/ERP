using System.Diagnostics.CodeAnalysis;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.Parameters;

/// <summary>
/// Desde dónde se lee un parámetro. Una sucursal siempre va con su empresa, que quien lee ya conoce: así la herencia
/// sucursal → empresa → tenant → valor por defecto no necesita consultar la jerarquía.
/// </summary>
public readonly record struct ParameterScope
{
    /// <summary>Todo el tenant.</summary>
    public static readonly ParameterScope Tenant;

    public Guid? CompanyId { get; private init; }

    public Guid? BranchId { get; private init; }

    public static ParameterScope Company(Guid companyId) => new() { CompanyId = companyId };

    public static ParameterScope Branch(Guid companyId, Guid branchId) => new() { CompanyId = companyId, BranchId = branchId };
}

/// <summary>Valores de los parámetros del tenant actual.</summary>
public interface IParameters
{
    /// <summary>El valor más concreto que haya: sucursal → empresa → tenant → por defecto.</summary>
    Task<T> GetAsync<T>(Parameter<T> parameter, ParameterScope scope, CancellationToken cancellationToken);
}

/// <summary>Todos los parámetros declarados por los módulos.</summary>
public sealed class ParameterCatalog
{
    private readonly Dictionary<string, ParameterDefinition> _byKey;

    public ParameterCatalog(IEnumerable<ParameterDefinition> definitions) =>
        _byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);

    public IReadOnlyCollection<ParameterDefinition> All => _byKey.Values;

    public bool TryGet(string key, [NotNullWhen(true)] out ParameterDefinition? definition) => _byKey.TryGetValue(key, out definition);
}

/// <summary>Errores de los parámetros. Sus códigos son contrato público.</summary>
public static class ParameterErrors
{
    public const int KeyMaxLength = 150;
    public const int TextMaxLength = 1000;

    public static readonly Error NotFound = Error.NotFound("platform.parameter.not_found", "El parámetro no existe.");

    public static readonly Error ValueInvalid =
        Error.Validation("platform.parameter.value_invalid", "El valor no es válido para este parámetro.");

    public static readonly Error LevelNotAllowed =
        Error.Validation("platform.parameter.level_not_allowed", "Este parámetro no se puede fijar en ese nivel.");

    public static readonly Error ScopeInvalid =
        Error.Validation("platform.parameter.scope_invalid", "La empresa o la sucursal indicada no existe.");
}

public static class ParameterServiceCollectionExtensions
{
    /// <summary>Declara los parámetros de un módulo; todas las claves deben empezar por <c>{moduleName}.</c>.</summary>
    public static IServiceCollection AddParameters(
        this IServiceCollection services, string moduleName, params ParameterDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el parámetro '{definition.Key}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        services.TryAddSingleton<ParameterCatalog>();
        return services;
    }
}
