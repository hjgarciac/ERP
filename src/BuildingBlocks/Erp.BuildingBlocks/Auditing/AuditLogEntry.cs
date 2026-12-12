using System.Net;
using Microsoft.EntityFrameworkCore;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>
/// Fila de <c>audit.audit_log</c>. Está en el modelo de cada DbContext de módulo para insertarse en la misma
/// transacción que el cambio: o quedan ambos o ninguno. La tabla la crea la migración de infraestructura.
/// </summary>
internal sealed class AuditLogEntry
{
    public const string Schema = "audit";
    public const string Table = "audit_log";

    public Guid Id { get; init; }

    public Guid TenantId { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public Guid UserId { get; init; }

    public required string Action { get; init; }

    /// <summary>Esquema del módulo (<c>catalog</c>, <c>sales</c>...).</summary>
    public required string Module { get; init; }

    public required string EntityType { get; init; }

    public required string EntityId { get; init; }

    /// <summary>JSON <c>{"columna": {"old": ..., "new": ...}}</c> con solo los campos cambiados.</summary>
    public required string Changes { get; init; }

    public IPAddress? IpAddress { get; init; }

    public required string CorrelationId { get; init; }

    public static void Configure(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AuditLogEntry>(entry =>
        {
            entry.ToTable(Table, Schema, table => table.ExcludeFromMigrations());
            entry.HasKey(e => new { e.TenantId, e.OccurredAt, e.Id });
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Changes).HasColumnType("jsonb");
        });
}

/// <summary>Valores de <c>audit_log.action</c>.</summary>
public static class AuditActions
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
}
