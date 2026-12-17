using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Parties.Infrastructure;

/// <summary>Filtros de la lista de terceros.</summary>
/// <param name="Search">Palabras del nombre o la identificación, en cualquier orden, sin importar tildes ni mayúsculas.</param>
/// <param name="Role">Solo los que tienen activo ese rol.</param>
/// <param name="CompanyId">Los que esa empresa puede usar: los suyos y los comunes.</param>
internal sealed record PartyFilter(string? Search, string? Role, bool? IsActive, Guid? CompanyId);

/// <summary>Tercero tal como se lista.</summary>
/// <param name="Roles">Los activos.</param>
internal sealed record PartyListItem(Party Party, IReadOnlyList<string> Roles);

/// <summary>Lista y búsqueda, ya limitadas a lo que el usuario puede ver.</summary>
internal sealed class PartyQueries(PartiesDbContext db, PartyAccess access)
{
    private static readonly Keyset<Party> ByName = Keyset.For<Party>().Ascending(p => p.DisplayName).Unique(p => p.Id);

    public async Task<Result<CursorPage<PartyListItem>>> ListAsync(PartyFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var companies = await access.GetCompaniesAsync(PartiesPermissions.Read, cancellationToken);
        if (companies.IsFailure)
        {
            return Result.Failure<CursorPage<PartyListItem>>(companies.Error);
        }

        var query = Apply(filter, db.Parties.AsNoTracking());
        if (!companies.Value.All)
        {
            var ids = companies.Value.Ids.Select(id => (Guid?)id).ToList();
            query = query.Where(p => p.CompanyId == null || ids.Contains(p.CompanyId));
        }

        return Result.Success(await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var found = await query.ToCursorPageAsync(ByName, page, ct);
                var ids = found.Items.Select(p => p.Id).ToList();
                var roles = (await db.Roles.AsNoTracking()
                        .Where(r => ids.Contains(r.PartyId) && r.IsActive)
                        .Select(r => new { r.PartyId, r.Role })
                        .ToListAsync(ct))
                    .ToLookup(r => r.PartyId, r => r.Role);
                return found.Map(p => new PartyListItem(p, [.. roles[p.Id].Order(StringComparer.Ordinal)]));
            },
            cancellationToken));
    }

    private IQueryable<Party> Apply(PartyFilter filter, IQueryable<Party> query)
    {
        foreach (var pattern in SearchTerms.Parse(filter.Search))
        {
            query = query.Where(p => EF.Functions.Like(p.SearchText, PartiesDbContext.Fold(pattern), "\\"));
        }

        if (filter.Role is { } role)
        {
            query = query.Where(p => db.Roles.Any(r => r.PartyId == p.Id && r.Role == role && r.IsActive));
        }

        if (filter.IsActive is { } isActive)
        {
            query = query.Where(p => p.IsActive == isActive);
        }

        return filter.CompanyId is { } company ? query.Where(p => p.CompanyId == null || p.CompanyId == company) : query;
    }
}
