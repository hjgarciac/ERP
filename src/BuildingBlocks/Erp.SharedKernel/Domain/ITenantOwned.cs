namespace Erp.SharedKernel.Domain;

/// <summary>Entidad de negocio que pertenece a un tenant. La infraestructura la aísla por <see cref="TenantId"/>.</summary>
public interface ITenantOwned
{
    Guid TenantId { get; }
}
