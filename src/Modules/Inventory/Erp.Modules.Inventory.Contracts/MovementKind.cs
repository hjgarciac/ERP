namespace Erp.Modules.Inventory.Contracts;

/// <summary>Por qué entra o sale mercancía.</summary>
public enum MovementKind
{
    /// <summary>Existencias con las que se empieza a usar el sistema.</summary>
    OpeningBalance = 1,

    PurchaseReceipt = 2,

    /// <summary>Se devuelve al proveedor.</summary>
    PurchaseReturn = 3,

    Sale = 4,

    /// <summary>La devuelve el cliente.</summary>
    SaleReturn = 5,

    TransferOut = 6,

    TransferIn = 7,

    /// <summary>Corrección: es el único que puede entrar o salir.</summary>
    Adjustment = 8,
}
