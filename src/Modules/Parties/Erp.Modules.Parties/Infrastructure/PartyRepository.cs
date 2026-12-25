using Erp.Localization.Abstractions.Parties;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Parties.Application;
using Erp.Modules.Parties.Contracts;
using Erp.Modules.Parties.Domain;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Parties.Infrastructure;

internal sealed class PartyRepository(PartiesDbContext db) : IPartyRepository
{
    public Task<Party?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Parties.FirstOrDefaultAsync(p => p.Id == id, ct), cancellationToken);

    public async Task<IReadOnlyList<Party>> FindManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await ToListAsync(db.Parties.AsNoTracking().Where(p => ids.Contains(p.Id)), cancellationToken);

    public Task<IReadOnlyList<PartyRole>> ListRolesAsync(Guid partyId, CancellationToken cancellationToken) =>
        ToListAsync(db.Roles.Where(r => r.PartyId == partyId).OrderBy(r => r.Role), cancellationToken);

    public Task<IReadOnlyList<PartyContact>> ListContactsAsync(Guid partyId, CancellationToken cancellationToken) =>
        ToListAsync(db.Contacts.Where(c => c.PartyId == partyId).OrderBy(c => c.Name).ThenBy(c => c.Id), cancellationToken);

    public Task<IReadOnlyList<PartyAddress>> ListAddressesAsync(Guid partyId, CancellationToken cancellationToken) =>
        ToListAsync(db.Addresses.Where(a => a.PartyId == partyId).OrderBy(a => a.Name).ThenBy(a => a.Id), cancellationToken);

    public Task<IReadOnlyList<PartyTaxEntry>> ListTaxAttributesAsync(Guid partyId, CancellationToken cancellationToken) =>
        ToListAsync(
            db.TaxAttributes.Where(a => a.PartyId == partyId).OrderByDescending(a => a.ValidFrom).ThenByDescending(a => a.Id),
            cancellationToken);

    public async Task<IReadOnlyList<PartyTaxEntry>> ListTaxAttributesAsync(IReadOnlyCollection<Guid> partyIds, CancellationToken cancellationToken) =>
        partyIds.Count == 0 ? [] : await ToListAsync(db.TaxAttributes.AsNoTracking().Where(a => partyIds.Contains(a.PartyId)), cancellationToken);

    public Task<bool> IsIdentificationTakenAsync(
        PartyIdentification identification, Guid? companyId, Guid? exceptId, CancellationToken cancellationToken)
    {
        var (type, number) = (identification.Type, identification.Number);
        var same = db.Parties.Where(p => p.IdType == type && p.IdNumber == number && p.Id != exceptId);
        if (companyId is not null)
        {
            same = same.Where(p => p.CompanyId == null || p.CompanyId == companyId);
        }

        return db.ExecuteInTenantTransactionAsync(ct => same.AnyAsync(ct), cancellationToken);
    }

    public void Add(object entity) => db.Add(entity);

    public uint GetRowVersion(object entity) => db.GetVersion(entity);

    public void ExpectRowVersion(object entity, uint rowVersion) => db.ExpectVersion(entity, rowVersion);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: PartyConfiguration.IdentificationIndex,
        })
        {
            throw new DomainException(PartyErrors.IdentificationTaken);
        }
    }

    public Task<T> ExecuteExclusivelyAsync<T>(string resource, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                await LockAsync(resource, ct);
                return await work(ct);
            },
            cancellationToken);

    public Task LockAsync(string resource, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended('parties:' || current_setting('app.tenant_id') || ':' || {resource}, 0))",
            cancellationToken);

    private Task<IReadOnlyList<T>> ToListAsync<T>(IQueryable<T> query, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<T>>(async ct => await query.ToListAsync(ct), cancellationToken);
}
