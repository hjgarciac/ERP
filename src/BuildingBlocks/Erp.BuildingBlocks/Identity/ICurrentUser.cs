namespace Erp.BuildingBlocks.Identity;

/// <summary>Usuario que ejecuta la operación; se usa en las columnas de auditoría <c>*_by</c>.</summary>
public interface ICurrentUser
{
    Guid UserId { get; }
}
