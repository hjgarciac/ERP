using System.Text.RegularExpressions;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.BuildingBlocks.FeatureFlags;

/// <summary>
/// Interruptor técnico para lanzar una función de forma gradual. Nace apagado; el operador de plataforma lo enciende para
/// un porcentaje de tenants o para uno concreto. No concede derechos: el plan y los permisos se comprueban aparte.
/// </summary>
public sealed partial record FeatureFlagDefinition
{
    /// <summary>Valida el nombre al declararlo, no al usarlo.</summary>
    /// <param name="name"><c>modulo.funcion</c> en minúsculas; estable.</param>
    /// <param name="descriptionKey">Clave de traducción para la consola de plataforma.</param>
    public FeatureFlagDefinition(string name, string descriptionKey)
    {
        if (name is null || !NamePattern().IsMatch(name))
        {
            throw new ArgumentException($"Flag '{name}' inválido: debe ser modulo.funcion en minúsculas (a-z, 0-9, _).", nameof(name));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(descriptionKey);
        Name = name;
        DescriptionKey = descriptionKey;
    }

    public string Name { get; }

    public string DescriptionKey { get; }

    public string Module => Name[..Name.IndexOf('.', StringComparison.Ordinal)];

    [GeneratedRegex("^[a-z][a-z0-9_]*\\.[a-z][a-z0-9_]{0,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}

/// <summary>Todos los flags declarados por los módulos.</summary>
public sealed class FeatureFlagCatalog
{
    private readonly Dictionary<string, FeatureFlagDefinition> _byName;

    public FeatureFlagCatalog(IEnumerable<FeatureFlagDefinition> definitions) =>
        _byName = definitions.ToDictionary(d => d.Name, StringComparer.Ordinal);

    public IReadOnlyCollection<FeatureFlagDefinition> All => _byName.Values;

    public bool Contains(string name) => _byName.ContainsKey(name);
}

/// <summary>Qué flags están encendidos para un tenant.</summary>
public interface IFeatureFlags
{
    /// <summary>Solo flags declarados por algún módulo.</summary>
    Task<IReadOnlyCollection<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken);
}

/// <summary>Sin módulo de plataforma: todos apagados.</summary>
internal sealed class NoFeatureFlags : IFeatureFlags
{
    public Task<IReadOnlyCollection<string>> GetEnabledAsync(Guid tenantId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<string>>([]);
}

public static class FeatureFlagExtensions
{
    /// <summary>Con el flag apagado la función no existe para el tenant: 404, como una ruta desconocida.</summary>
    public static readonly Error Unavailable = Error.NotFound("platform.function_unavailable", "Esta función no está disponible.");

    /// <summary>Declara los flags de un módulo; todos deben empezar por <c>{moduleName}.</c>.</summary>
    public static IServiceCollection AddFeatureFlags(
        this IServiceCollection services, string moduleName, params FeatureFlagDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!string.Equals(definition.Module, moduleName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el flag '{definition.Name}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        return services.AddErpFeatureFlags();
    }

    /// <summary>Catálogo y valor por defecto. Idempotente.</summary>
    public static IServiceCollection AddErpFeatureFlags(this IServiceCollection services)
    {
        services.TryAddSingleton<FeatureFlagCatalog>();
        services.TryAddSingleton<IFeatureFlags, NoFeatureFlags>();
        return services;
    }

    /// <summary>Si el flag está encendido para el tenant. Falla si ningún módulo lo declaró (p. ej. un nombre mal escrito).</summary>
    public static async Task<bool> IsEnabledAsync(
        this IFeatureFlags flags, FeatureFlagDefinition flag, Guid tenantId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flags);
        ArgumentNullException.ThrowIfNull(flag);
        return (await flags.GetEnabledAsync(tenantId, cancellationToken)).Contains(flag.Name, StringComparer.Ordinal);
    }

    /// <summary>
    /// El endpoint responde 404 <c>platform.function_unavailable</c> con el flag apagado para el tenant. Se comprueba
    /// después del plan y de los permisos, que siguen siendo obligatorios.
    /// </summary>
    public static TBuilder RequireFeatureFlag<TBuilder>(this TBuilder builder, FeatureFlagDefinition flag)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(flag);
        return builder.AddEndpointFilter(async (context, next) =>
        {
            var services = context.HttpContext.RequestServices;
            var tenantId = services.GetRequiredService<ITenantContext>().TenantId
                ?? throw new InvalidOperationException("Un flag por tenant exige un endpoint con tenant.");
            return await services.GetRequiredService<IFeatureFlags>().IsEnabledAsync(flag, tenantId, context.HttpContext.RequestAborted)
                ? await next(context)
                : Unavailable.ToProblem();
        });
    }
}
