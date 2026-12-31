using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Organization.Application;

internal sealed record BranchDetails(string? Code, string? Name, string? Address, string? TimeZone, bool IsActive, string? MunicipalityCode);

internal sealed record WarehouseDetails(string? Code, string? Name, WarehouseType Type, bool AllowsNegativeStock, bool IsActive);

internal sealed record LocationDetails(Guid? ParentId, string? Code, string? Name, bool IsActive);

/// <summary>
/// Altas y cambios de empresas, sucursales, almacenes y ubicaciones. Nada se borra: se desactiva, de abajo arriba. El permiso
/// sobre cada registro lo comprueba el endpoint.
/// </summary>
internal sealed class StructureAdministration(
    IStructureRepository repository,
    IScopeTreeSource scopes,
    IEntitlements entitlements,
    ICurrenciesApi currencies,
    AvailablePackages packages,
    IIntegrationEventPublisher events,
    ITenantContext tenant)
{
    public const string MultiWarehouseFeature = "multi_warehouse";

    public Task<Result<Company>> CreateCompanyAsync(CompanyDetails details, CancellationToken cancellationToken) =>
        CreateAsync(
            async ct => await CheckCurrencyAsync(details.BaseCurrency, ct) ??
                        (details.IsActive ? await CheckCompanyLimitAsync(ct) : null),
            async ct =>
            {
                var created = Company.Create(details, await packages.ListAsync(ct));
                if (created.IsSuccess)
                {
                    PublishLocalization(created.Value);
                }

                return created;
            },
            cancellationToken);

    public Task<Result<Company>> UpdateCompanyAsync(Guid id, CompanyDetails details, uint? rowVersion, CancellationToken cancellationToken) =>
        UpdateAsync(
            ct => repository.FindCompanyAsync(id, ct),
            OrganizationErrors.CompanyNotFound,
            rowVersion,
            async (company, ct) =>
            {
                // La que ya tenía se conserva aunque después la hayan deshabilitado.
                var error = details.BaseCurrency == company.BaseCurrency ? null : await CheckCurrencyAsync(details.BaseCurrency, ct);
                if (details.IsActive && !company.IsActive)
                {
                    error ??= await CheckCompanyLimitAsync(ct);
                }
                else if (!details.IsActive && company.IsActive && await repository.HasActiveBranchesAsync(id, ct))
                {
                    error ??= OrganizationErrors.HasActiveChildren;
                }

                if (error is not null)
                {
                    return Result.Failure(error);
                }

                var before = (company.LocalizationPackage, company.LocalizationVersion);
                var changed = company.Change(details, await packages.ListAsync(ct), await repository.HasIssuedDocumentsAsync(id, ct));
                if (changed.IsSuccess && before != (company.LocalizationPackage, company.LocalizationVersion))
                {
                    PublishLocalization(company);
                }

                return changed;
            },
            cancellationToken);

    public Task<Result<Branch>> CreateBranchAsync(Guid companyId, BranchDetails details, CancellationToken cancellationToken) =>
        CreateAsync(
            async ct => await repository.FindCompanyAsync(companyId, ct) switch
            {
                null => OrganizationErrors.CompanyNotFound,
                { IsActive: false } => OrganizationErrors.ParentInactive,
                _ => details.IsActive ? await CheckBranchLimitAsync(ct) : null,
            },
            async ct => await CheckTimeZoneAsync(
                Branch.Create(companyId, details.Code, details.Name, details.Address, details.TimeZone, details.IsActive, details.MunicipalityCode), ct),
            cancellationToken);

    public Task<Result<Branch>> UpdateBranchAsync(Guid id, BranchDetails details, uint? rowVersion, CancellationToken cancellationToken) =>
        UpdateAsync(
            ct => repository.FindBranchAsync(id, ct),
            OrganizationErrors.BranchNotFound,
            rowVersion,
            async (branch, ct) =>
            {
                Error? error = null;
                if (details.IsActive && !branch.IsActive)
                {
                    error = await repository.FindCompanyAsync(branch.CompanyId, ct) is { IsActive: true }
                        ? await CheckBranchLimitAsync(ct)
                        : OrganizationErrors.ParentInactive;
                }
                else if (!details.IsActive && branch.IsActive && await repository.HasActiveWarehousesOrSeriesAsync(id, ct))
                {
                    error = OrganizationErrors.HasActiveChildren;
                }

                if (error is not null)
                {
                    return Result.Failure(error);
                }

                var changed = branch.Change(
                    details.Code, details.Name, details.Address, details.TimeZone, details.IsActive, details.MunicipalityCode);
                return changed.IsFailure || await repository.TimeZoneExistsAsync(branch.TimeZone, ct)
                    ? changed
                    : Result.Failure(OrganizationErrors.TimeZoneInvalid);
            },
            cancellationToken);

    public Task<Result<Warehouse>> CreateWarehouseAsync(Guid branchId, WarehouseDetails details, CancellationToken cancellationToken) =>
        CreateAsync(
            async ct => await repository.FindBranchAsync(branchId, ct) switch
            {
                null => OrganizationErrors.BranchNotFound,
                { IsActive: false } => OrganizationErrors.ParentInactive,
                _ => details.IsActive ? await CheckWarehouseLimitAsync(ct) : null,
            },
            _ => Task.FromResult(Warehouse.Create(
                branchId, details.Code, details.Name, details.Type, details.AllowsNegativeStock, details.IsActive)),
            cancellationToken);

    public Task<Result<Warehouse>> UpdateWarehouseAsync(
        Guid id, WarehouseDetails details, uint? rowVersion, CancellationToken cancellationToken) =>
        UpdateAsync(
            ct => repository.FindWarehouseAsync(id, ct),
            OrganizationErrors.WarehouseNotFound,
            rowVersion,
            async (warehouse, ct) =>
            {
                if (details.IsActive && !warehouse.IsActive)
                {
                    var error = await repository.FindBranchAsync(warehouse.BranchId, ct) is { IsActive: true }
                        ? await CheckWarehouseLimitAsync(ct)
                        : OrganizationErrors.ParentInactive;
                    if (error is not null)
                    {
                        return Result.Failure(error);
                    }
                }

                return warehouse.Change(details.Code, details.Name, details.Type, details.AllowsNegativeStock, details.IsActive);
            },
            cancellationToken);

    public Task<Result<Location>> CreateLocationAsync(Guid warehouseId, LocationDetails details, CancellationToken cancellationToken) =>
        CreateAsync(
            async ct => await repository.FindWarehouseAsync(warehouseId, ct) switch
            {
                null => OrganizationErrors.WarehouseNotFound,
                { IsActive: false } => OrganizationErrors.ParentInactive,
                _ => null,
            },
            async ct => Location.Create(
                warehouseId, details.ParentId, await GetPathAsync(warehouseId, details.ParentId, ct), details.Code, details.Name, details.IsActive),
            cancellationToken);

    /// <summary>También la mueve dentro del almacén, con todo lo que contiene.</summary>
    public Task<Result<Location>> UpdateLocationAsync(
        Guid id, LocationDetails details, uint? rowVersion, CancellationToken cancellationToken) =>
        UpdateAsync(
            ct => repository.FindLocationAsync(id, ct),
            OrganizationErrors.LocationNotFound,
            rowVersion,
            async (location, ct) => location.Change(
                details.ParentId, await GetPathAsync(location.WarehouseId, details.ParentId, ct), details.Code, details.Name, details.IsActive),
            cancellationToken);

    private async Task<Result<T>> CreateAsync<T>(
        Func<CancellationToken, Task<Error?>> check, Func<CancellationToken, Task<Result<T>>> create, CancellationToken cancellationToken)
        where T : class
    {
        var result = await repository.ExecuteExclusivelyAsync(
            async ct =>
            {
                if (await check(ct) is { } error)
                {
                    return Result.Failure<T>(error);
                }

                var created = await create(ct);
                if (created.IsSuccess)
                {
                    repository.Add(created.Value);
                    await repository.SaveChangesAsync(ct);
                }

                return created;
            },
            cancellationToken);
        if (result.IsSuccess)
        {
            await scopes.InvalidateAsync();
        }

        return result;
    }

    private Task<Result<T>> UpdateAsync<T>(
        Func<CancellationToken, Task<T?>> find,
        Error notFound,
        uint? rowVersion,
        Func<T, CancellationToken, Task<Result>> change,
        CancellationToken cancellationToken)
        where T : class =>
        repository.ExecuteExclusivelyAsync(
            async ct =>
            {
                if (await find(ct) is not { } entity)
                {
                    return Result.Failure<T>(notFound);
                }

                repository.ExpectRowVersion(entity, rowVersion ?? throw new DomainException(CommonErrors.ConcurrencyConflict));
                var changed = await change(entity, ct);
                if (changed.IsFailure)
                {
                    return Result.Failure<T>(changed.Error);
                }

                await repository.SaveChangesAsync(ct);
                return Result.Success(entity);
            },
            cancellationToken);

    /// <summary>El worker le aplica a la empresa los datos de esa versión; sale por el outbox, con el mismo guardado.</summary>
    private void PublishLocalization(Company company)
    {
        if (company is { LocalizationPackage: { } package, LocalizationVersion: { } version })
        {
            events.Publish(new CompanyLocalizationChanged(company.Id, package, version));
        }
    }

    private async Task<Error?> CheckCurrencyAsync(string? code, CancellationToken cancellationToken) =>
        (await currencies.ListEnabledAsync(cancellationToken)).Any(c => c.Code == code) ? null : OrganizationErrors.CurrencyNotEnabled;

    private async Task<Error?> CheckCompanyLimitAsync(CancellationToken cancellationToken) =>
        (await GetEntitlementsAsync(cancellationToken)).Included.Companies is { } max &&
        await repository.CountActiveCompaniesAsync(cancellationToken) >= max
            ? OrganizationErrors.CompanyLimitReached.With("max", max)
            : null;

    private async Task<Error?> CheckBranchLimitAsync(CancellationToken cancellationToken) =>
        (await GetEntitlementsAsync(cancellationToken)).Included.Branches is { } max &&
        await repository.CountActiveBranchesAsync(cancellationToken) >= max
            ? OrganizationErrors.BranchLimitReached.With("max", max)
            : null;

    private async Task<Error?> CheckWarehouseLimitAsync(CancellationToken cancellationToken) =>
        await repository.AnyActiveWarehouseAsync(cancellationToken) &&
        !(await GetEntitlementsAsync(cancellationToken)).HasFeature(MultiWarehouseFeature)
            ? OrganizationErrors.MultiWarehouseRequired
            : null;

    private Task<TenantEntitlements> GetEntitlementsAsync(CancellationToken cancellationToken) =>
        entitlements.GetAsync(tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto."), cancellationToken);

    private async Task<Result<Branch>> CheckTimeZoneAsync(Result<Branch> branch, CancellationToken cancellationToken) =>
        branch.IsFailure || await repository.TimeZoneExistsAsync(branch.Value.TimeZone, cancellationToken)
            ? branch
            : Result.Failure<Branch>(OrganizationErrors.TimeZoneInvalid);

    private async Task<IReadOnlyCollection<Guid>> GetPathAsync(Guid warehouseId, Guid? locationId, CancellationToken cancellationToken) =>
        locationId is { } id ? await repository.GetLocationPathAsync(warehouseId, id, cancellationToken) : [];
}
