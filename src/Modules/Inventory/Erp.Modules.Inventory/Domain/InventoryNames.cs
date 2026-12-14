using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Cómo se guardan los valores de las enumeraciones.</summary>
internal static class InventoryNames
{
    private static readonly Dictionary<MovementKind, string> Kinds = new()
    {
        [MovementKind.OpeningBalance] = "opening_balance",
        [MovementKind.PurchaseReceipt] = "purchase_receipt",
        [MovementKind.PurchaseReturn] = "purchase_return",
        [MovementKind.Sale] = "sale",
        [MovementKind.SaleReturn] = "sale_return",
        [MovementKind.TransferOut] = "transfer_out",
        [MovementKind.TransferIn] = "transfer_in",
        [MovementKind.Adjustment] = "adjustment",
    };

    private static readonly Dictionary<SerialStatus, string> SerialStatuses = new()
    {
        [SerialStatus.InStock] = "in_stock",
        [SerialStatus.Issued] = "issued",
    };

    private static readonly Dictionary<ReservationStatus, string> ReservationStatuses = new()
    {
        [ReservationStatus.Active] = "active",
        [ReservationStatus.Consumed] = "consumed",
        [ReservationStatus.Released] = "released",
        [ReservationStatus.Expired] = "expired",
    };

    public static string Of(MovementKind kind) => Kinds[kind];

    public static string Of(SerialStatus status) => SerialStatuses[status];

    public static string Of(ReservationStatus status) => ReservationStatuses[status];

    public static MovementKind ReadKind(string name) => Kinds.First(k => k.Value == name).Key;

    public static SerialStatus ReadSerialStatus(string name) => SerialStatuses.First(s => s.Value == name).Key;

    public static ReservationStatus ReadReservationStatus(string name) => ReservationStatuses.First(s => s.Value == name).Key;
}
