namespace Erp.BuildingBlocks.Persistence;

/// <summary>Columnas de auditoría que <see cref="ModuleDbContext"/> agrega a toda tabla como propiedades sombra; las llena la auditoría.</summary>
public static class AuditColumns
{
    public const string CreatedAt = "created_at";
    public const string CreatedBy = "created_by";
    public const string UpdatedAt = "updated_at";
    public const string UpdatedBy = "updated_by";
}
