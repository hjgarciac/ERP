using Erp.BuildingBlocks.Identity;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>
/// Tipo de documento que se crea y se aprueba. Lo declara su módulo; cada tenant decide si quien crea puede aprobar.
/// </summary>
public sealed record ApprovableResource
{
    /// <summary>Declara un tipo de documento que se aprueba.</summary>
    /// <param name="type">Clave estable <c>modulo.recurso</c>.</param>
    /// <param name="descriptionKey">Clave de traducción del nombre visible.</param>
    public ApprovableResource(string type, string descriptionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(descriptionKey);
        Type = type;
        DescriptionKey = descriptionKey;
    }

    public string Type { get; }

    public string DescriptionKey { get; }

    /// <summary>Si la regla se aplica cuando el tenant no ha decidido nada.</summary>
    public bool EnforcedByDefault { get; init; } = true;
}

/// <summary>Todos los tipos de documento aprobables declarados.</summary>
public sealed class ApprovableResourceCatalog
{
    private readonly Dictionary<string, ApprovableResource> _byType;

    public ApprovableResourceCatalog(IEnumerable<ApprovableResource> resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        _byType = new Dictionary<string, ApprovableResource>(StringComparer.Ordinal);
        foreach (var resource in resources)
        {
            if (!_byType.TryAdd(resource.Type, resource))
            {
                throw new InvalidOperationException($"El recurso aprobable '{resource.Type}' está declarado más de una vez.");
            }
        }
    }

    public IReadOnlyCollection<ApprovableResource> All => _byType.Values;

    public ApprovableResource? Find(string type) => _byType.GetValueOrDefault(type);
}

/// <summary>Lo que cada tenant decidió sobre la regla. Lo implementa el módulo de identidad.</summary>
public interface ISegregationRules
{
    /// <summary><c>null</c> si el tenant no la ha configurado para ese tipo.</summary>
    Task<bool?> FindAsync(string resourceType, CancellationToken cancellationToken);
}

/// <summary>Segregación de funciones: quien crea no aprueba.</summary>
public interface ISegregationOfDuties
{
    /// <summary>
    /// Llamar al aprobar, en la misma operación. <paramref name="createdBy"/> es la columna <c>created_by</c> del documento.
    /// </summary>
    Task<Result> CheckApprovalAsync(string resourceType, Guid createdBy, CancellationToken cancellationToken);
}

internal sealed class SegregationOfDuties(ApprovableResourceCatalog catalog, ISegregationRules rules, ICurrentUser user) : ISegregationOfDuties
{
    public async Task<Result> CheckApprovalAsync(string resourceType, Guid createdBy, CancellationToken cancellationToken)
    {
        var resource = catalog.Find(resourceType)
            ?? throw new InvalidOperationException($"Ningún módulo declaró el recurso aprobable '{resourceType}'.");
        if (createdBy != user.UserId)
        {
            return Result.Success();
        }

        return await rules.FindAsync(resourceType, cancellationToken) ?? resource.EnforcedByDefault
            ? Result.Failure(AccessErrors.CreatorCannotApprove)
            : Result.Success();
    }
}

/// <summary>Sin módulo de identidad rige lo declarado en código.</summary>
internal sealed class NoSegregationRules : ISegregationRules
{
    public Task<bool?> FindAsync(string resourceType, CancellationToken cancellationToken) => Task.FromResult<bool?>(null);
}
