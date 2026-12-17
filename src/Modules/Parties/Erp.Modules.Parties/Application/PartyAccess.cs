using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Parties.Application;

/// <summary>
/// A qué terceros alcanza un permiso. Un tercero es de una empresa o común a todas, así que basta con tener el permiso en algo
/// de esa empresa: quien vende en una sucursal trabaja con los clientes de toda su empresa.
/// </summary>
internal sealed class PartyAccess(PermissionEvaluator evaluator, IScopeResolver scopes, ITenantContext tenant, ICurrentUser user)
{
    /// <summary>Empresas cuyos terceros alcanza, además de los comunes.</summary>
    public async Task<Result<AllowedScopes>> GetCompaniesAsync(string permission, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var grants = await evaluator.EvaluateAsync(tenantId, user.UserId, permission, ScopeDemand.Anywhere, cancellationToken);
        if (grants.IsFailure)
        {
            return Result.Failure<AllowedScopes>(grants.Error);
        }

        if (grants.Value.Any(g => g.Scope is null))
        {
            return Result.Success(AllowedScopes.Everything);
        }

        var companies = new HashSet<Guid>();
        foreach (var scope in grants.Value.Select(g => g.Scope!.Value).Distinct())
        {
            companies.UnionWith((await scopes.GetContainingAsync(scope, cancellationToken))
                .Where(s => s.Kind == DataScopeKind.Company).Select(s => s.Id));
        }

        return Result.Success(AllowedScopes.Only(companies));
    }

    /// <summary>Comprueba el permiso sobre los terceros de esa empresa, o sobre los comunes.</summary>
    /// <param name="permission">Permiso.</param>
    /// <param name="companyId">Empresa del tercero; <c>null</c> = común.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result> AuthorizeAsync(string permission, Guid? companyId, CancellationToken cancellationToken)
    {
        var companies = await GetCompaniesAsync(permission, cancellationToken);
        return companies.IsFailure ? Result.Failure(companies.Error)
            : companyId is not { } company || companies.Value.Contains(company) ? Result.Success()
            : Result.Failure(AccessErrors.ScopeDenied);
    }
}
