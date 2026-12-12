using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.BuildingBlocks.Auditing;

/// <summary>Por defecto toda entidad de módulo se audita con todos sus campos; aquí están las excepciones.</summary>
public static class AuditModelExtensions
{
    private const string SensitiveAnnotation = "Erp:AuditSensitive";
    private const string ExcludedAnnotation = "Erp:AuditExcluded";

    /// <summary>El cambio se registra pero sin los valores (secretos, datos personales protegidos).</summary>
    public static PropertyBuilder<TProperty> IsAuditSensitive<TProperty>(this PropertyBuilder<TProperty> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.HasAnnotation(SensitiveAnnotation, true);
    }

    /// <summary>
    /// No registra cambios de esta entidad en <c>audit.audit_log</c> (sí llena <c>created/updated</c>). Solo para tablas
    /// técnicas o de muy alto volumen; obliga a dejar el motivo escrito.
    /// </summary>
    public static EntityTypeBuilder<TEntity> ExcludeFromAudit<TEntity>(this EntityTypeBuilder<TEntity> entity, string reason)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        entity.Metadata.SetAnnotation(ExcludedAnnotation, reason);
        return entity;
    }

    internal static bool IsAuditSensitive(this IReadOnlyProperty property) => property.FindAnnotation(SensitiveAnnotation) is not null;

    internal static bool IsExcludedFromAudit(this IReadOnlyEntityType entityType) => entityType.FindAnnotation(ExcludedAnnotation) is not null;
}
