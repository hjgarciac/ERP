using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>
/// Al guardar un <see cref="ModuleDbContext"/>: llena <c>created/updated at/by</c> y agrega a la misma transacción una
/// fila de <c>audit.audit_log</c> por entidad cambiada. <c>ExecuteUpdate/ExecuteDelete</c> y el SQL crudo no pasan por
/// aquí: quien los use debe llenar las columnas y, si el cambio es relevante, auditarlo.
/// </summary>
internal sealed class AuditSaveChangesInterceptor(
    ICurrentUser currentUser, TimeProvider clock, IRequestInfo request, ITenantContext tenant)
    : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Audit(eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Audit(eventData);
        return ValueTask.FromResult(result);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        DetachAuditEntries(eventData);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        DetachAuditEntries(eventData);
        return ValueTask.FromResult(result);
    }

    // Si el guardado falla y se reintenta, la auditoría se calcula de nuevo.
    public override void SaveChangesFailed(DbContextErrorEventData eventData) => DetachAuditEntries(eventData);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        DetachAuditEntries(eventData);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => DetachAuditEntries(eventData);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        DetachAuditEntries(eventData);
        return Task.CompletedTask;
    }

    private void Audit(DbContextEventData eventData)
    {
        if (eventData.Context is not ModuleDbContext context)
        {
            return;
        }

        var changed = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is not AuditLogEntry)
            .ToList();
        if (changed.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var userId = currentUser.UserId;
        var log = new List<AuditLogEntry>(changed.Count);
        foreach (var entry in changed)
        {
            Stamp(entry, now, userId);
            if (!entry.Metadata.IsExcludedFromAudit() && AuditDiff.Compute(entry) is { } changes)
            {
                log.Add(new AuditLogEntry
                {
                    Id = Guid.CreateVersion7(now),
                    TenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto; no se puede auditar el cambio."),
                    OccurredAt = now,
                    UserId = userId,
                    Action = entry.State switch
                    {
                        EntityState.Added => AuditActions.Created,
                        EntityState.Deleted => AuditActions.Deleted,
                        _ => AuditActions.Updated,
                    },
                    Module = context.Schema,
                    EntityType = entry.Metadata.ShortName(),
                    EntityId = AuditDiff.EntityId(entry),
                    Changes = changes,
                    IpAddress = request.IpAddress,
                    CorrelationId = request.CorrelationId,
                });
            }
        }

        context.AddRange(log);
    }

    private static void Stamp(EntityEntry entry, DateTimeOffset now, Guid userId)
    {
        if (entry.Metadata.IsOwned())
        {
            return; // Vive en la fila (o bajo la auditoría) de su dueño: no tiene columnas propias.
        }

        if (entry.State == EntityState.Added)
        {
            entry.Property(AuditColumns.CreatedAt).CurrentValue = now;
            entry.Property(AuditColumns.CreatedBy).CurrentValue = userId;
        }
        else if (entry.State == EntityState.Modified)
        {
            entry.Property(AuditColumns.CreatedAt).IsModified = false;
            entry.Property(AuditColumns.CreatedBy).IsModified = false;
            entry.Property(AuditColumns.UpdatedAt).CurrentValue = now;
            entry.Property(AuditColumns.UpdatedBy).CurrentValue = userId;
        }
    }

    private static void DetachAuditEntries(DbContextEventData eventData)
    {
        foreach (var entry in eventData.Context?.ChangeTracker.Entries<AuditLogEntry>().ToList() ?? [])
        {
            entry.State = EntityState.Detached;
        }
    }
}
