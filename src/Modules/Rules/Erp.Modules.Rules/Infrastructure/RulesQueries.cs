using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Rules.Infrastructure;

/// <summary>Listas del módulo. Los conjuntos van sin sus reglas.</summary>
internal sealed class RulesQueries(RulesDbContext db)
{
    private const string LikeEscape = "\\";

    private static readonly Keyset<RuleSet> ByCode = Keyset.For<RuleSet>().Ascending(s => s.Code).Unique(s => s.Id);
    private static readonly Keyset<RuleSet> ByVersion = Keyset.For<RuleSet>().Descending(s => s.Version).Unique(s => s.Id);
    private static readonly Keyset<ValueUnitValue> ByPeriod =
        Keyset.For<ValueUnitValue>().Ascending(u => u.Code).Ascending(u => u.ValidFrom).Unique(u => u.Id);

    /// <summary>La última versión de cada conjunto, sea borrador o publicada.</summary>
    public Task<CursorPage<RuleSet>> ListLatestAsync(string? search, PageRequest page, CancellationToken cancellationToken)
    {
        var query = db.RuleSets.AsNoTracking().Where(s => !db.RuleSets.Any(o => o.Code == s.Code && o.Version > s.Version));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = Pattern(search);
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern, LikeEscape) || EF.Functions.ILike(s.Code, pattern, LikeEscape));
        }

        return db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(ByCode, page, ct), cancellationToken);
    }

    /// <summary>De la más reciente a la más antigua.</summary>
    public Task<CursorPage<RuleSet>> ListVersionsAsync(string code, PageRequest page, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.RuleSets.AsNoTracking().Where(s => s.Code == code).ToCursorPageAsync(ByVersion, page, ct), cancellationToken);

    public Task<CursorPage<(ValueUnitValue Unit, uint RowVersion)>> ListUnitsAsync(
        string? search, PageRequest page, CancellationToken cancellationToken)
    {
        // Con seguimiento: la versión de fila es una propiedad que solo conoce el contexto.
        IQueryable<ValueUnitValue> query = db.ValueUnits;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = Pattern(search);
            query = query.Where(u => EF.Functions.ILike(u.Code, pattern, LikeEscape));
        }

        return db.ExecuteInTenantTransactionAsync(
            async ct => (await query.ToCursorPageAsync(ByPeriod, page, ct)).Map(u => (u, db.GetVersion(u))), cancellationToken);
    }

    private static string Pattern(string search) =>
        "%" + search.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
