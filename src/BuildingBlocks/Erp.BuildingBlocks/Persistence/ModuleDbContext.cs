using System.Linq.Expressions;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Tenancy;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Base de los DbContext de módulo: esquema propio, filtro global por tenant, columnas de auditoría
/// y nombres snake_case. La segunda defensa (RLS) la aplica <see cref="TenantSessionInterceptor"/>.
/// </summary>
public abstract class ModuleDbContext : DbContext
{
    /// <summary>Nombre del filtro de consulta por tenant (para <c>IgnoreQueryFilters([TenantFilter])</c>).</summary>
    public const string TenantFilter = "tenant";

    private readonly ITenantContext _tenant;
    private readonly ICurrentUser _currentUser;
    private readonly TimeProvider _clock;

    protected ModuleDbContext(
        DbContextOptions options,
        ITenantContext tenant,
        ICurrentUser currentUser,
        TimeProvider clock)
        : base(options)
    {
        _tenant = tenant;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>Esquema de BD del módulo (p. ej. <c>catalog</c>).</summary>
    public abstract string Schema { get; }

    /// <summary>Tenant actual; falla si no hay tenant, para no devolver ni escribir datos sin aislar.</summary>
    protected Guid CurrentTenantId => _tenant.TenantId
        ?? throw new InvalidOperationException("No hay tenant en el contexto; no se puede acceder a datos de negocio.");

    /// <summary>Para <see cref="TenantIdValueGenerator"/>.</summary>
    internal Guid TenantIdForNewEntities => CurrentTenantId;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareForSave();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        PrepareForSave();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        ConfigureModel(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => !e.IsOwned()).ToList())
        {
            var entity = modelBuilder.Entity(entityType.ClrType);
            entity.Property<DateTimeOffset>(AuditColumns.CreatedAt);
            entity.Property<Guid>(AuditColumns.CreatedBy);
            entity.Property<DateTimeOffset?>(AuditColumns.UpdatedAt);
            entity.Property<Guid?>(AuditColumns.UpdatedBy);

            if (typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType))
            {
                ApplyTenantConventions(entity);
                entity.HasQueryFilter(TenantFilter, BuildTenantFilter(entityType.ClrType));
            }
        }

        ApplySnakeCaseNames(modelBuilder);
    }

    /// <summary>
    /// Convención de entidades de tenant (CLAUDE.md, multi-tenancy): <c>tenant_id</c> primera columna de la tabla, de la
    /// PK y de cada índice; asignado al insertar si la entidad no lo trae; prohibido cambiarlo después de guardar.
    /// Si el módulo configuró una PK o un índice sin <c>tenant_id</c> al principio, se corrige aquí.
    /// </summary>
    private static void ApplyTenantConventions(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder entity)
    {
        var entityType = entity.Metadata;
        var tenantProperty = entity.Property<Guid>(nameof(ITenantOwned.TenantId))
            .HasColumnOrder(0)
            .ValueGeneratedOnAdd()
            .HasValueGenerator<TenantIdValueGenerator>()
            .Metadata;
        tenantProperty.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Throw);

        var primaryKey = entityType.FindPrimaryKey()
            ?? throw new InvalidOperationException($"{entityType.DisplayName()}: una entidad de tenant necesita clave primaria.");
        if (primaryKey.Properties[0] != tenantProperty)
        {
            entity.HasKey([tenantProperty.Name, .. primaryKey.Properties.Where(p => p != tenantProperty).Select(p => p.Name)]);
        }

        foreach (var index in entityType.GetIndexes().Where(i => i.Properties[0] != tenantProperty).ToList())
        {
            var columns = new[] { tenantProperty.Name }
                .Concat(index.Properties.Where(p => p != tenantProperty).Select(p => p.Name))
                .ToArray();
            var (name, isUnique, filter) = (index.Name, index.IsUnique, index.GetFilter());
            entityType.RemoveIndex(index);
            var rebuilt = name is null ? entity.HasIndex(columns) : entity.HasIndex(columns, name);
            rebuilt.IsUnique(isUnique);
            if (filter is not null)
            {
                rebuilt.HasFilter(filter);
            }
        }
    }

    /// <summary>Configuración propia del módulo (tablas, claves, índices).</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    private LambdaExpression BuildTenantFilter(Type clrType)
    {
        // e => e.TenantId == this.CurrentTenantId  (EF parametriza la propiedad del contexto por consulta)
        var entity = Expression.Parameter(clrType, "e");
        var body = Expression.Equal(
            Expression.Property(entity, nameof(ITenantOwned.TenantId)),
            Expression.Property(Expression.Constant(this), nameof(CurrentTenantId)));
        return Expression.Lambda(body, entity);
    }

    private static void ApplySnakeCaseNames(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var table = entityType.GetTableName();
            if (table is not null)
            {
                entityType.SetTableName(SnakeCase.Convert(table));
            }

            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(SnakeCase.Convert(property.GetColumnName()));
            }
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var key in entityType.GetKeys())
            {
                key.SetName(SnakeCase.Convert(key.GetName()!));
            }

            foreach (var index in entityType.GetIndexes())
            {
                index.SetDatabaseName(SnakeCase.Convert(index.GetDatabaseName()!));
            }

            foreach (var foreignKey in entityType.GetForeignKeys())
            {
                foreignKey.SetConstraintName(SnakeCase.Convert(foreignKey.GetConstraintName()!));
            }
        }
    }

    private void PrepareForSave()
    {
        var now = _clock.GetUtcNow();
        var userId = _currentUser.UserId;

        foreach (var entry in ChangeTracker.Entries())
        {
            // También en borrados: RLS los bloquearía, pero como un conflicto de concurrencia que oculta la causa.
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
                entry.Entity is ITenantOwned owned)
            {
                if (owned.TenantId != CurrentTenantId)
                {
                    throw new InvalidOperationException(
                        $"Se intentó guardar {entry.Metadata.DisplayName()} de otro tenant.");
                }

                // tenant_id es parte de la PK (EF ya lo impide); se comprueba también por si alguien lo saca de la clave.
                var tenantProperty = entry.Property(nameof(ITenantOwned.TenantId));
                if (entry.State == EntityState.Modified &&
                    (tenantProperty.IsModified || !Equals(tenantProperty.OriginalValue, tenantProperty.CurrentValue)))
                {
                    throw new InvalidOperationException(
                        $"No se puede cambiar el tenant de {entry.Metadata.DisplayName()}.");
                }
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Property(AuditColumns.CreatedAt).CurrentValue = now;
                    entry.Property(AuditColumns.CreatedBy).CurrentValue = userId;
                    break;
                case EntityState.Modified:
                    entry.Property(AuditColumns.CreatedAt).IsModified = false;
                    entry.Property(AuditColumns.CreatedBy).IsModified = false;
                    entry.Property(AuditColumns.UpdatedAt).CurrentValue = now;
                    entry.Property(AuditColumns.UpdatedBy).CurrentValue = userId;
                    break;
                default:
                    break;
            }
        }
    }
}
