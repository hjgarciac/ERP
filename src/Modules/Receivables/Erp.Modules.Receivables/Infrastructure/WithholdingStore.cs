using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Receivables.Infrastructure;

internal sealed class WithholdingStore(ReceivablesDbContext db, ITenantContext tenant) : IWithholdingStore
{
    public const string NumberIndex = "ix_withholding_received_number";

    public async Task<Result> AddAsync(
        WithholdingReceived withholding, IReadOnlyList<WithholdingReceivedLine> lines, CancellationToken cancellationToken)
    {
        db.Add(withholding);
        db.AddRange(lines);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: NumberIndex })
        {
            return Result.Failure(ReceivablesErrors.WithholdingNumberTaken.With("number", withholding.Number));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return Result.Failure(ReceivablesErrors.ItemMismatch);
        }
    }

    public async Task<WithholdingReceived?> LockAsync(Guid id, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM receivables.withholding_received WHERE tenant_id = {tenant.TenantId} AND id = {id} FOR UPDATE", cancellationToken);
        return await db.Withholdings.FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
    }

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

internal sealed record WithholdingFilter(Guid? BranchId, Guid? PartyId, string? TaxCode, bool? Voided, DateOnly? From, DateOnly? To);

/// <summary>Un comprobante con sus líneas y la factura de cada una.</summary>
internal sealed record WithholdingView(WithholdingReceived Withholding, IReadOnlyList<(WithholdingReceivedLine Line, OpenItem Item)> Lines);

/// <summary>Lecturas de comprobantes recibidos, en las sucursales donde el usuario tiene el permiso.</summary>
internal sealed class WithholdingQueries(ReceivablesDbContext db, IAccessControl access)
{
    private static readonly Keyset<WithholdingReceived> Newest = Keyset.For<WithholdingReceived>().Unique(w => w.Id, descending: true);

    public async Task<CursorPage<WithholdingReceived>> ListAsync(WithholdingFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(ReceivablesPermissions.WithholdingRead, DataScopeKind.Branch, cancellationToken);
        var query = db.Withholdings.AsNoTracking().WhereInScope(allowed, w => w.BranchId);
        query = filter.BranchId is null ? query : query.Where(w => w.BranchId == filter.BranchId);
        query = filter.PartyId is null ? query : query.Where(w => w.PartyId == filter.PartyId);
        query = filter.TaxCode is null ? query : query.Where(w => w.TaxCode == filter.TaxCode);
        query = filter.Voided is null ? query : query.Where(w => w.VoidedAt != null == filter.Voided);
        query = filter.From is null ? query : query.Where(w => w.CertificateDate >= filter.From);
        query = filter.To is null ? query : query.Where(w => w.CertificateDate <= filter.To);
        return await db.ExecuteInTenantTransactionAsync(ct => query.ToCursorPageAsync(Newest, page, ct), cancellationToken);
    }

    /// <summary>El comprobante con su detalle; <c>null</c> si no existe o el usuario no lo puede ver.</summary>
    public async Task<WithholdingView?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await db.ExecuteInTenantTransactionAsync(
            ct => db.Withholdings.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct), cancellationToken);
        if (found is null ||
            (await access.AuthorizeAsync(ReceivablesPermissions.WithholdingRead, ReceivablesAccess.Branch(found.BranchId), cancellationToken)).IsFailure)
        {
            return null;
        }

        return await db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var lines = await (from line in db.WithholdingLines.AsNoTracking()
                                   join item in db.Items.AsNoTracking() on line.OpenItemId equals item.Id
                                   where line.WithholdingId == id
                                   orderby line.LineNumber
                                   select new { line, item }).ToListAsync(ct);
                return new WithholdingView(found, [.. lines.Select(l => (l.line, l.item))]);
            },
            cancellationToken);
    }
}
