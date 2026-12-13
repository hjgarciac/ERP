using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;

namespace Erp.Modules.Rules.Application;

/// <summary>Versiones de los conjuntos del tenant actual; siempre con sus reglas.</summary>
internal interface IRuleSetRepository
{
    Task<RuleSet?> FindAsync(Guid ruleSetId, CancellationToken cancellationToken);

    Task<RuleSet?> FindDraftAsync(string code, CancellationToken cancellationToken);

    /// <summary>La que rige: la última publicada.</summary>
    Task<RuleSet?> FindCurrentAsync(string code, CancellationToken cancellationToken);

    /// <summary>Id de la que rige, sin leer sus reglas.</summary>
    Task<Guid?> FindCurrentIdAsync(string code, CancellationToken cancellationToken);

    void Add(RuleSet ruleSet);

    /// <summary>Descarta un borrador con sus reglas.</summary>
    void Remove(RuleSet ruleSet);

    /// <summary>Versión de la fila para detectar ediciones simultáneas; cambia también al editar una regla.</summary>
    uint GetRowVersion(RuleSet ruleSet);

    /// <summary>Exige que nadie haya cambiado el conjunto ni sus reglas desde que se leyó esa versión.</summary>
    void ExpectRowVersion(RuleSet ruleSet, uint rowVersion);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Olvida en todos los procesos qué versiones rigen en un tenant.</summary>
public interface IRuleSetCache
{
    /// <summary>Falla si la caché no responde: el mensaje debe reintentarse.</summary>
    Task InvalidateAsync(Guid tenantId);

    Task TryInvalidateAsync(Guid tenantId);
}

/// <summary>Valores de las unidades del tenant actual.</summary>
internal interface IValueUnitRepository
{
    /// <summary>Todos, por código y fecha.</summary>
    Task<IReadOnlyList<ValueUnitValue>> ListAsync(CancellationToken cancellationToken);

    void Add(ValueUnitValue value);

    void Remove(ValueUnitValue value);

    uint GetRowVersion(ValueUnitValue value);

    void ExpectRowVersion(ValueUnitValue value, uint rowVersion);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// En una transacción y de uno en uno por tenant: si no, dos altas simultáneas podrían solapar sus periodos sin verse.
    /// </summary>
    Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}
