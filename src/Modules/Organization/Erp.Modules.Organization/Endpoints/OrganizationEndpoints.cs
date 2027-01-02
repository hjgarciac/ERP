using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Idempotency;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Translations;
using Erp.BuildingBlocks.Validation;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Currencies.Contracts;
using Erp.Modules.Organization.Application;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Organization.Domain;
using Erp.Modules.Organization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Erp.Modules.Organization.Endpoints;

/// <summary>
/// Con <c>RequirePermissionInAnyScope</c> el endpoint comprueba después el permiso sobre la empresa, sucursal o almacén
/// concreto: su id viene en el body o en el registro.
/// </summary>
internal static class OrganizationEndpoints
{
    public const string Route = "/api/v1/organization";
    public const string CompaniesRoute = Route + "/companies";
    public const string BranchesRoute = Route + "/branches";
    public const string WarehousesRoute = Route + "/warehouses";
    public const string LocationsRoute = Route + "/locations";

    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var organization = endpoints.MapGroup(Route).WithTags("Organization");
        organization.MapGet("/context", GetContextAsync)
            .AllowWithoutPermission("Solo devuelve las empresas, sucursales y almacenes donde el usuario tiene algún permiso.")
            .WithName("GetOrganizationContext");
        organization.MapGet("/options", GetOptionsAsync)
            .AllowWithoutPermission("Listas comunes para los formularios, sin datos de ninguna empresa.")
            .WithName("GetOrganizationOptions");
        MapCompanies(endpoints.MapGroup(CompaniesRoute).WithTags("Companies"));
        MapBranches(endpoints.MapGroup(BranchesRoute).WithTags("Branches"));
        MapWarehouses(endpoints.MapGroup(WarehousesRoute).WithTags("Warehouses"));
        endpoints.MapGroup(LocationsRoute).WithTags("Warehouses").MapPut("/{locationId:guid}", UpdateLocationAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.LocationsManage)
            .RequireIdempotency<UpdateLocationRequest>()
            .WithValidation<UpdateLocationRequest>()
            .WithName("UpdateLocation");
        endpoints.MapNumberingEndpoints();
        return endpoints;
    }

    private static void MapCompanies(RouteGroupBuilder companies)
    {
        companies.MapGet("/", ListCompaniesAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.StructureRead).WithName("ListCompanies");
        companies.MapPost("/", CreateCompanyAsync)
            .RequirePermission(OrganizationPermissions.CompaniesManage)
            .RequireIdempotency<SaveCompanyRequest>()
            .WithValidation<SaveCompanyRequest>()
            .WithName("CreateCompany");
        companies.MapPut("/{companyId:guid}", UpdateCompanyAsync)
            .RequirePermission(OrganizationPermissions.CompaniesManage)
            .RequireIdempotency<SaveCompanyRequest>()
            .WithValidation<SaveCompanyRequest>()
            .WithName("UpdateCompany");
    }

    private static void MapBranches(RouteGroupBuilder branches)
    {
        branches.MapGet("/", ListBranchesAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.StructureRead).WithName("ListBranches");
        branches.MapPost("/", CreateBranchAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.BranchesManage)
            .RequireIdempotency<CreateBranchRequest>()
            .WithValidation<CreateBranchRequest>()
            .WithName("CreateBranch");
        branches.MapPut("/{branchId:guid}", UpdateBranchAsync)
            .RequirePermission(OrganizationPermissions.BranchesManage, DataScopeKind.Branch, "branchId")
            .RequireIdempotency<UpdateBranchRequest>()
            .WithValidation<UpdateBranchRequest>()
            .WithName("UpdateBranch");
    }

    private static void MapWarehouses(RouteGroupBuilder warehouses)
    {
        warehouses.MapGet("/", ListWarehousesAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.StructureRead).WithName("ListWarehouses");
        warehouses.MapPost("/", CreateWarehouseAsync)
            .RequirePermissionInAnyScope(OrganizationPermissions.WarehousesManage)
            .RequireIdempotency<CreateWarehouseRequest>()
            .WithValidation<CreateWarehouseRequest>()
            .WithName("CreateWarehouse");
        warehouses.MapPut("/{warehouseId:guid}", UpdateWarehouseAsync)
            .RequirePermission(OrganizationPermissions.WarehousesManage, DataScopeKind.Warehouse, "warehouseId")
            .RequireIdempotency<UpdateWarehouseRequest>()
            .WithValidation<UpdateWarehouseRequest>()
            .WithName("UpdateWarehouse");
        warehouses.MapGet("/{warehouseId:guid}/locations", ListLocationsAsync)
            .RequirePermission(OrganizationPermissions.StructureRead, DataScopeKind.Warehouse, "warehouseId").WithName("ListLocations");
        warehouses.MapPost("/{warehouseId:guid}/locations", CreateLocationAsync)
            .RequirePermission(OrganizationPermissions.LocationsManage, DataScopeKind.Warehouse, "warehouseId")
            .RequireIdempotency<CreateLocationRequest>()
            .WithValidation<CreateLocationRequest>()
            .WithName("CreateLocation");
    }

    private static async Task<Ok<OrganizationContextResponse>> GetContextAsync(
        ITenantContext tenant, ICurrentUser user, IPermissionResolver permissions, OrganizationContextReader reader,
        IWithholdingCertificates certificates, CancellationToken cancellationToken)
    {
        var grants = await permissions.GetGrantsAsync(tenant.TenantId!.Value, user.UserId, cancellationToken);
        return TypedResults.Ok(OrganizationContextResponse.From(
            await reader.ReadAsync(grants, cancellationToken), [.. (await certificates.TaxesByCompanyAsync(cancellationToken)).Keys]));
    }

    private static async Task<Ok<OrganizationOptionsResponse>> GetOptionsAsync(
        HttpRequest request, ICurrenciesApi currencies, DocumentTypeCatalog documentTypes, InstalledPackages installed,
        AvailablePackages available, IWithholdingCertificates certificates, TranslationCatalog translations, CancellationToken cancellationToken)
    {
        var language = translations.Resolve(
            request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1).Select(l => l.Value.Value));
        string TextOf(string key) => translations.Find(language, key) ?? key;
        return TypedResults.Ok(new OrganizationOptionsResponse(
            installed.Countries,
            [.. (await currencies.ListEnabledAsync(cancellationToken)).Select(c => c.Code)],
            await documentTypes.OfferedAsync(certificates, cancellationToken),
            [.. (await available.ListAsync(cancellationToken)).Select(p => LocalizationPackageResponse.From(
                p, TextOf, key => translations.Find(language, key)))]));
    }

    private static async Task<Ok<CursorPage<CompanyResponse>>> ListCompaniesAsync(
        [AsParameters] PageRequest page, OrganizationQueries queries, IStructureRepository structure, CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListCompaniesAsync(page, cancellationToken))
            .Map(c => CompanyResponse.From(c, structure.GetRowVersion(c))));

    private static async Task<Results<Created<CompanyResponse>, ProblemHttpResult>> CreateCompanyAsync(
        SaveCompanyRequest request, StructureAdministration administration, IStructureRepository structure, CancellationToken cancellationToken)
    {
        var result = await administration.CreateCompanyAsync(request.ToDetails(), cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{CompaniesRoute}/{result.Value.Id}", CompanyResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CompanyResponse>, ProblemHttpResult>> UpdateCompanyAsync(
        Guid companyId, SaveCompanyRequest request, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var result = await administration.UpdateCompanyAsync(companyId, request.ToDetails(), request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(CompanyResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<CursorPage<BranchResponse>>> ListBranchesAsync(
        Guid? companyId, [AsParameters] PageRequest page, OrganizationQueries queries, IStructureRepository structure,
        CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListBranchesAsync(companyId, page, cancellationToken))
            .Map(b => BranchResponse.From(b, structure.GetRowVersion(b))));

    private static async Task<Results<Created<BranchResponse>, ProblemHttpResult>> CreateBranchAsync(
        CreateBranchRequest request, IAccessControl access, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var companyId = request.CompanyId!.Value;
        var allowed = await access.AuthorizeAsync(
            OrganizationPermissions.BranchesManage, new DataScopeRef(DataScopeKind.Company, companyId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var details = new BranchDetails(request.Code, request.Name, request.Address, request.TimeZone, request.IsActive!.Value, request.MunicipalityCode);
        var result = await administration.CreateBranchAsync(companyId, details, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created($"{BranchesRoute}/{result.Value.Id}", BranchResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<BranchResponse>, ProblemHttpResult>> UpdateBranchAsync(
        Guid branchId, UpdateBranchRequest request, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var details = new BranchDetails(request.Code, request.Name, request.Address, request.TimeZone, request.IsActive!.Value, request.MunicipalityCode);
        var result = await administration.UpdateBranchAsync(branchId, details, request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(BranchResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Ok<CursorPage<WarehouseResponse>>> ListWarehousesAsync(
        Guid? branchId, [AsParameters] PageRequest page, OrganizationQueries queries, IStructureRepository structure,
        CancellationToken cancellationToken) =>
        TypedResults.Ok((await queries.ListWarehousesAsync(branchId, page, cancellationToken))
            .Map(w => WarehouseResponse.From(w, structure.GetRowVersion(w))));

    private static async Task<Results<Created<WarehouseResponse>, ProblemHttpResult>> CreateWarehouseAsync(
        CreateWarehouseRequest request, IAccessControl access, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var branchId = request.BranchId!.Value;
        var allowed = await access.AuthorizeAsync(
            OrganizationPermissions.WarehousesManage, new DataScopeRef(DataScopeKind.Branch, branchId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var details = new WarehouseDetails(
            request.Code, request.Name, OrganizationNames.ReadWarehouseType(request.Type!), request.AllowsNegativeStock!.Value,
            request.IsActive!.Value);
        var result = await administration.CreateWarehouseAsync(branchId, details, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{WarehousesRoute}/{result.Value.Id}", WarehouseResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<WarehouseResponse>, ProblemHttpResult>> UpdateWarehouseAsync(
        Guid warehouseId, UpdateWarehouseRequest request, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var details = new WarehouseDetails(
            request.Code, request.Name, OrganizationNames.ReadWarehouseType(request.Type!), request.AllowsNegativeStock!.Value,
            request.IsActive!.Value);
        var result = await administration.UpdateWarehouseAsync(warehouseId, details, request.RowVersion, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Ok(WarehouseResponse.From(result.Value, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<Ok<CursorPage<LocationResponse>>, ProblemHttpResult>> ListLocationsAsync(
        Guid warehouseId, Guid? parentId, [AsParameters] PageRequest page, OrganizationQueries queries, IStructureRepository structure,
        CancellationToken cancellationToken) =>
        await structure.FindWarehouseAsync(warehouseId, cancellationToken) is null
            ? OrganizationErrors.WarehouseNotFound.ToTypedProblem()
            : TypedResults.Ok((await queries.ListLocationsAsync(warehouseId, parentId, page, cancellationToken))
                .Map(l => LocationResponse.From(l.Location, l.HasChildren, structure.GetRowVersion(l.Location))));

    private static async Task<Results<Created<LocationResponse>, ProblemHttpResult>> CreateLocationAsync(
        Guid warehouseId, CreateLocationRequest request, StructureAdministration administration, IStructureRepository structure,
        CancellationToken cancellationToken)
    {
        var details = new LocationDetails(request.ParentId, request.Code, request.Name, request.IsActive!.Value);
        var result = await administration.CreateLocationAsync(warehouseId, details, cancellationToken);
        return result.IsSuccess
            ? TypedResults.Created(
                $"{LocationsRoute}/{result.Value.Id}",
                LocationResponse.From(result.Value, hasChildren: false, structure.GetRowVersion(result.Value)))
            : result.Error.ToTypedProblem();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> UpdateLocationAsync(
        Guid locationId, UpdateLocationRequest request, IAccessControl access, StructureAdministration administration,
        IStructureRepository structure, CancellationToken cancellationToken)
    {
        if (await structure.FindLocationAsync(locationId, cancellationToken) is not { } location)
        {
            return OrganizationErrors.LocationNotFound.ToTypedProblem();
        }

        var allowed = await access.AuthorizeAsync(
            OrganizationPermissions.LocationsManage, new DataScopeRef(DataScopeKind.Warehouse, location.WarehouseId), cancellationToken);
        if (allowed.IsFailure)
        {
            return allowed.Error.ToTypedProblem();
        }

        var details = new LocationDetails(request.ParentId, request.Code, request.Name, request.IsActive!.Value);
        var result = await administration.UpdateLocationAsync(locationId, details, request.RowVersion, cancellationToken);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToTypedProblem();
    }
}
