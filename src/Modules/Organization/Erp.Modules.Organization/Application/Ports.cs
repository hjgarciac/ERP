using Erp.Modules.Organization.Domain;

namespace Erp.Modules.Organization.Application;

/// <summary>Empresas, sucursales, almacenes y ubicaciones del tenant actual.</summary>
internal interface IStructureRepository
{
    Task<Company?> FindCompanyAsync(Guid id, CancellationToken cancellationToken);

    Task<Branch?> FindBranchAsync(Guid id, CancellationToken cancellationToken);

    Task<Warehouse?> FindWarehouseAsync(Guid id, CancellationToken cancellationToken);

    Task<Location?> FindLocationAsync(Guid id, CancellationToken cancellationToken);

    Task<int> CountActiveCompaniesAsync(CancellationToken cancellationToken);

    Task<int> CountActiveBranchesAsync(CancellationToken cancellationToken);

    Task<bool> AnyActiveWarehouseAsync(CancellationToken cancellationToken);

    Task<bool> HasActiveBranchesAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Almacenes o series activos.</summary>
    Task<bool> HasActiveWarehousesOrSeriesAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Si alguna serie de la empresa ya numeró.</summary>
    Task<bool> HasIssuedDocumentsAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>La ubicación y las que la contienen; vacío si no es de ese almacén.</summary>
    Task<IReadOnlyCollection<Guid>> GetLocationPathAsync(Guid warehouseId, Guid locationId, CancellationToken cancellationToken);

    /// <summary>Si la base conoce la zona: es ella quien calcula las fechas de la sucursal.</summary>
    Task<bool> TimeZoneExistsAsync(string timeZone, CancellationToken cancellationToken);

    void Add(object entity);

    uint GetRowVersion(object entity);

    void ExpectRowVersion(object entity, uint rowVersion);

    /// <summary>Un código o una identificación repetidos lanzan el error de dominio correspondiente.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// En una transacción y de uno en uno por tenant: los límites del plan y lo que depende de cada registro no los cubre
    /// ningún índice.
    /// </summary>
    Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);
}

/// <summary>Series de numeración del tenant actual.</summary>
internal interface INumberingSeriesRepository
{
    Task<NumberingSeries?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Con la fila bloqueada hasta el fin de la transacción: nadie numera con ella mientras tanto.</summary>
    Task<NumberingSeries?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Las de ese tipo de documento en la sucursal, activas o no.</summary>
    Task<IReadOnlyList<NumberingSeries>> ListAsync(Guid branchId, string documentType, CancellationToken cancellationToken);

    Task<IReadOnlyList<NumberingSeries>> ListActiveAsync(CancellationToken cancellationToken);

    /// <summary>Las que podrían compartir números con una de esa empresa, tipo y prefijo.</summary>
    Task<IReadOnlyList<NumberingSeries>> ListWithPrefixAsync(
        Guid companyId, string documentType, string prefix, CancellationToken cancellationToken);

    /// <summary>Fecha de hoy en cada sucursal, según su zona horaria.</summary>
    Task<IReadOnlyDictionary<Guid, DateOnly>> GetTodayAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken cancellationToken);

    /// <summary>Qué hora era en la sucursal en ese instante, según su zona horaria; <c>null</c> si no existe.</summary>
    Task<DateTime?> FindLocalTimeAsync(Guid branchId, DateTimeOffset instant, CancellationToken cancellationToken);

    /// <summary>Apunta el aviso del día; <c>false</c> si otro proceso ya lo hizo.</summary>
    Task<bool> TryMarkAlertedAsync(Guid id, DateOnly today, CancellationToken cancellationToken);
}

/// <summary>Quién contiene a quién en el tenant actual.</summary>
internal interface IScopeTreeSource
{
    /// <summary>Jerarquía completa del tenant.</summary>
    /// <param name="fresh"><c>true</c> = directamente de la base, p. ej. porque falta uno recién creado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<ScopeTree> GetAsync(bool fresh, CancellationToken cancellationToken);

    /// <summary>Tras confirmar un alta.</summary>
    Task InvalidateAsync();
}
