using Erp.SharedKernel.Domain;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Lote de un producto. Se crea con su primera entrada.</summary>
public sealed class Lot : TenantOwnedEntity<Guid>
{
    private Lot(Guid id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    /// <summary>Único en el producto, en mayúsculas.</summary>
    public string Number { get; private set; } = string.Empty;

    /// <summary>Último día en que sirve; <c>null</c> si el producto no controla vencimiento.</summary>
    public DateOnly? ExpiresOn { get; private set; }
}

public enum SerialStatus
{
    InStock = 1,

    /// <summary>Salió y no ha vuelto.</summary>
    Issued = 2,
}

/// <summary>Unidad identificada de un producto: está en un solo lugar o ya salió.</summary>
public sealed class Serial : TenantOwnedEntity<Guid>
{
    private Serial(Guid id)
        : base(id)
    {
    }

    public Guid ProductId { get; private set; }

    /// <summary>Único en el producto, en mayúsculas.</summary>
    public string Number { get; private set; } = string.Empty;

    public SerialStatus Status { get; private set; }

    public Guid? LotId { get; private set; }

    /// <summary>Dónde está; <c>null</c> si salió.</summary>
    public Guid? WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }
}
