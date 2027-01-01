namespace Erp.Modules.Organization.Contracts;

/// <summary>
/// Almacenes y ubicaciones del tenant actual. No comprueba permisos: es para procesos de otros módulos, que ya los
/// comprobaron. Los que no existen no vienen en la respuesta.
/// </summary>
public interface IOrganizationDirectory
{
    Task<IReadOnlyDictionary<Guid, WarehouseDto>> FindWarehousesAsync(
        IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<Guid, LocationDto>> FindLocationsAsync(
        IReadOnlyCollection<Guid> locationIds, CancellationToken cancellationToken);

    /// <summary>Almacenes de tránsito activos de una empresa, por código; vacío si no tiene.</summary>
    Task<IReadOnlyList<WarehouseDto>> ListTransitWarehousesAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>Almacenes con esos códigos, de cualquier sucursal (para importaciones; puede haber varios por código).</summary>
    Task<IReadOnlyList<WarehouseDto>> FindWarehousesByCodeAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken);

    /// <summary>Almacenes de la sucursal, activos o no; vacío si no existe.</summary>
    Task<IReadOnlyList<Guid>> ListBranchWarehousesAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Ubicaciones de esos almacenes.</summary>
    Task<IReadOnlyList<LocationDto>> ListLocationsAsync(IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken);

    /// <summary>Empresa con esa identificación fiscal; <c>null</c> si no hay ninguna.</summary>
    Task<Guid?> FindCompanyByTaxIdAsync(string taxId, CancellationToken cancellationToken);

    /// <summary>La sucursal con su empresa; <c>null</c> si no existe.</summary>
    Task<BranchDto?> FindBranchAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Qué hora era en la zona horaria de la sucursal en ese instante; <c>null</c> si no existe.</summary>
    Task<DateTime?> FindLocalTimeAsync(Guid branchId, DateTimeOffset instant, CancellationToken cancellationToken);

    /// <summary>La empresa con su moneda y sus sucursales; <c>null</c> si no existe.</summary>
    Task<CompanyDto?> FindCompanyAsync(Guid companyId, CancellationToken cancellationToken);

    /// <summary>La serie con la que se numeró un documento, para imprimirla; <c>null</c> si no existe.</summary>
    Task<NumberingSeriesDto?> FindSeriesAsync(Guid seriesId, CancellationToken cancellationToken);

    /// <summary>Empresas del tenant, para los procesos que recorren todas (cierres, alertas).</summary>
    Task<IReadOnlyList<Guid>> ListCompaniesAsync(CancellationToken cancellationToken);
}

/// <summary>Almacén y lo que otros módulos necesitan de su sucursal y su empresa.</summary>
/// <param name="Code">Único en la sucursal.</param>
/// <param name="CompanyTaxId">Identificación fiscal de la empresa, si la tiene.</param>
/// <param name="AllowsNegativeStock">Si se puede despachar más de lo que hay.</param>
/// <param name="Today">Fecha de hoy en la zona horaria de la sucursal.</param>
/// <param name="IsTransit">Guarda lo que va de un almacén a otro; no es un lugar físico.</param>
public sealed record WarehouseDto(
    Guid Id,
    string Code,
    string Name,
    Guid BranchId,
    string BranchCode,
    Guid CompanyId,
    string? CompanyTaxId,
    bool AllowsNegativeStock,
    bool IsActive,
    DateOnly Today,
    bool IsTransit = false);

/// <summary>Lugar dentro de un almacén.</summary>
/// <param name="Code">Único en el almacén.</param>
public sealed record LocationDto(Guid Id, Guid WarehouseId, string Code, string Name, bool IsActive);

/// <summary>Rango y vigencia de una serie de numeración.</summary>
/// <param name="RangeTo"><c>null</c> si el rango no tiene fin.</param>
/// <param name="ValidTo">Último día; <c>null</c> si no vence.</param>
public sealed record NumberingSeriesDto(Guid Id, string Prefix, long RangeFrom, long? RangeTo, DateOnly ValidFrom, DateOnly? ValidTo);

/// <summary>Sucursal y lo que otros módulos necesitan de su empresa.</summary>
/// <param name="CompanyBaseCurrency">Moneda en la que la empresa lleva sus cuentas (ISO 4217).</param>
/// <param name="IsActive">La sucursal y su empresa lo están.</param>
/// <param name="Today">Fecha de hoy en la zona horaria de la sucursal.</param>
public sealed record BranchDto(Guid Id, string Code, string Name, Guid CompanyId, string CompanyBaseCurrency, bool IsActive, DateOnly Today);

/// <summary>Empresa y lo que los reportes necesitan de ella.</summary>
/// <param name="BaseCurrency">Moneda en la que lleva sus cuentas (ISO 4217).</param>
/// <param name="Branches">Todas sus sucursales, activas o no, por código.</param>
public sealed record CompanyDto(Guid Id, string Name, string BaseCurrency, IReadOnlyList<CompanyBranchDto> Branches);

/// <summary>Sucursal de una empresa, con su fecha de hoy.</summary>
/// <param name="Today">Fecha de hoy en la zona horaria de la sucursal.</param>
/// <param name="TimeZone">Zona horaria IANA.</param>
public sealed record CompanyBranchDto(Guid Id, string Code, string Name, DateOnly Today, string TimeZone);
