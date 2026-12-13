using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Rules.Application;
using Erp.Modules.Rules.Domain.RuleSets;
using Erp.Modules.Rules.Domain.ValueUnits;
using Erp.Rules;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Rules.Infrastructure;

internal sealed class RuleSetRepository(RulesDbContext db) : IRuleSetRepository
{
    public Task<RuleSet?> FindAsync(Guid ruleSetId, CancellationToken cancellationToken) =>
        FindAsync(sets => sets.Where(s => s.Id == ruleSetId), cancellationToken);

    public Task<RuleSet?> FindDraftAsync(string code, CancellationToken cancellationToken) =>
        FindAsync(sets => sets.Where(s => s.Code == code && s.Status == RuleSetStatus.Draft), cancellationToken);

    public Task<RuleSet?> FindCurrentAsync(string code, CancellationToken cancellationToken) =>
        FindAsync(sets => sets.Where(s => s.Code == code && s.Status == RuleSetStatus.Published), cancellationToken);

    public Task<Guid?> FindCurrentIdAsync(string code, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => db.RuleSets.Where(s => s.Code == code && s.Status == RuleSetStatus.Published)
                .OrderByDescending(s => s.Version).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct),
            cancellationToken);

    public void Add(RuleSet ruleSet) => db.RuleSets.Add(ruleSet);

    public void Remove(RuleSet ruleSet) => db.RuleSets.Remove(ruleSet);

    public uint GetRowVersion(RuleSet ruleSet) => db.GetVersion(ruleSet);

    public void ExpectRowVersion(RuleSet ruleSet, uint rowVersion)
    {
        db.ExpectVersion(ruleSet, rowVersion);
        Touch(ruleSet);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        db.ChangeTracker.DetectChanges();

        // Editar una regla cambia la versión del conjunto: así no se puede publicar mientras otro edita sus reglas.
        var edited = db.ChangeTracker.Entries<RuleSetRule>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.RuleSetId)
            .ToHashSet();
        foreach (var ruleSet in db.ChangeTracker.Entries<RuleSet>().Where(e => edited.Contains(e.Entity.Id)).Select(e => e.Entity).ToList())
        {
            Touch(ruleSet);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (Translate(ex.InnerException as PostgresException) is { } error)
        {
            throw new DomainException(error);
        }
    }

    public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(work, cancellationToken);

    private Task<RuleSet?> FindAsync(Func<IQueryable<RuleSet>, IQueryable<RuleSet>> filter, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            ct => filter(db.RuleSets).Include(s => s.Rules).OrderByDescending(s => s.Version).FirstOrDefaultAsync(ct), cancellationToken);

    private void Touch(RuleSet ruleSet)
    {
        var entry = db.Entry(ruleSet);
        if (entry.State is EntityState.Unchanged or EntityState.Modified)
        {
            entry.Property(s => s.Name).IsModified = true;
        }
    }

    private static Error? Translate(PostgresException? exception) => exception switch
    {
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: RuleSetConfiguration.VersionIndex or RuleSetConfiguration.DraftIndex,
        } => RuleSetErrors.AlreadyExists,
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: RuleSetRuleConfiguration.CodeIndex } => RuleErrors.RuleCodeInvalid,
        { SqlState: PostgresErrorCodes.RestrictViolation } => RuleSetErrors.Immutable,
        _ => null,
    };
}

internal sealed class ValueUnitRepository(RulesDbContext db) : IValueUnitRepository
{
    public Task<IReadOnlyList<ValueUnitValue>> ListAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<ValueUnitValue>>(
            async ct => await db.ValueUnits.OrderBy(u => u.Code).ThenBy(u => u.ValidFrom).ToListAsync(ct), cancellationToken);

    public void Add(ValueUnitValue value) => db.ValueUnits.Add(value);

    public void Remove(ValueUnitValue value) => db.ValueUnits.Remove(value);

    public uint GetRowVersion(ValueUnitValue value) => db.GetVersion(value);

    public void ExpectRowVersion(ValueUnitValue value, uint rowVersion) => db.ExpectVersion(value, rowVersion);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ValueUnitConfiguration.StartIndex,
        })
        {
            throw new DomainException(RuleErrors.ValueUnitOverlap);
        }
    }

    public Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended('rules.value_unit:' || current_setting('app.tenant_id'), 0))", ct);
                return await work(ct);
            },
            cancellationToken);
}
