using Erp.BuildingBlocks.Authorization;
using Erp.Modules.Organization.Contracts;
using Erp.Modules.Reports.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Reports.Application;

/// <summary>Empresa del reporte y qué parte de ella ve el usuario.</summary>
/// <param name="Places">Sucursales o almacenes; <c>null</c> = todos los de la empresa.</param>
/// <param name="Today">La fecha más adelantada de sus sucursales.</param>
internal sealed record ReportScope(CompanyDto Company, IReadOnlyCollection<Guid>? Places, DateOnly Today);

internal sealed record ReportPeriod(DateOnly From, DateOnly To)
{
    /// <summary>Días de un reporte: lo que cabe en el tiempo máximo de una consulta.</summary>
    public const int MaxDays = 366 * 5;

    /// <summary>Sin fechas, lo que va del mes.</summary>
    public static Result<ReportPeriod> Create(DateOnly? from, DateOnly? to, DateOnly today)
    {
        var last = to ?? today;
        var first = from ?? new DateOnly(last.Year, last.Month, 1);
        return last < first || last.DayNumber - first.DayNumber >= MaxDays
            ? Result.Failure<ReportPeriod>(ReportErrors.PeriodInvalid.With("max", MaxDays))
            : Result.Success(new ReportPeriod(first, last));
    }
}

internal sealed class ReportScopes(IAccessControl access, IOrganizationDirectory organization, TimeProvider clock)
{
    /// <summary>Una sucursal ajena no se distingue de una que no existe.</summary>
    public async Task<Result<ReportScope>> BranchesAsync(string permission, Guid companyId, Guid? branchId, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(permission, DataScopeKind.Branch, cancellationToken);
        var company = await organization.FindCompanyAsync(companyId, cancellationToken);
        var visible = company?.Branches.Where(b => allowed.Contains(b.Id) && (branchId is null || b.Id == branchId)).Select(b => b.Id).ToList();
        return company is null || visible is null || visible.Count == 0
            ? Result.Failure<ReportScope>(ReportErrors.CompanyNotFound)
            : Result.Success(new ReportScope(company, visible.Count == company.Branches.Count ? null : visible, TodayOf(company)));
    }

    public async Task<Result<ReportScope>> WarehousesAsync(
        string permission, Guid companyId, Guid? branchId, Guid? warehouseId, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(permission, DataScopeKind.Warehouse, cancellationToken);
        var company = await organization.FindCompanyAsync(companyId, cancellationToken);
        if (company is null || (!allowed.All && allowed.Ids.Count == 0))
        {
            return Result.Failure<ReportScope>(ReportErrors.CompanyNotFound);
        }

        var places = allowed.All ? null : allowed.Ids;
        if (branchId is { } branch)
        {
            places = Within(places, await organization.ListBranchWarehousesAsync(branch, cancellationToken));
        }

        if (warehouseId is { } warehouse)
        {
            places = Within(places, [warehouse]);
        }

        // Los almacenes permitidos pueden ser de otra empresa: entonces, para esta, no ve nada.
        if (places is not null &&
            !(await organization.FindWarehousesAsync(places, cancellationToken)).Values.Any(w => w.CompanyId == companyId))
        {
            return Result.Failure<ReportScope>(ReportErrors.CompanyNotFound);
        }

        return Result.Success(new ReportScope(company, places, TodayOf(company)));
    }

    private static List<Guid> Within(IReadOnlyCollection<Guid>? allowed, IReadOnlyCollection<Guid> asked) =>
        [.. allowed is null ? asked : asked.Where(allowed.Contains)];

    private DateOnly TodayOf(CompanyDto company) =>
        company.Branches.Count == 0 ? DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime) : company.Branches.Max(b => b.Today);
}
