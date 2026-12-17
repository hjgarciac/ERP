using Erp.Modules.Inventory.Contracts;

namespace Erp.Modules.Inventory.Domain;

/// <summary>Cómo se guardan los valores de las enumeraciones (y cómo los ve la API).</summary>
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

    public static readonly EnumNames<CostBasis> CostBases = new(
        (CostBasis.Document, "document"), (CostBasis.Average, "average"), (CostBasis.Transfer, "transfer"));

    public static readonly EnumNames<AdjustmentReason> AdjustmentReasons = new(
        (AdjustmentReason.PhysicalCount, "physical_count"), (AdjustmentReason.Damage, "damage"), (AdjustmentReason.Loss, "loss"),
        (AdjustmentReason.Expiry, "expiry"), (AdjustmentReason.Correction, "correction"),
        (AdjustmentReason.TransferDifference, "transfer_difference"), (AdjustmentReason.Other, "other"));

    public static readonly EnumNames<AdjustmentStatus> AdjustmentStatuses = new(
        (AdjustmentStatus.PendingApproval, "pending_approval"), (AdjustmentStatus.Posted, "posted"), (AdjustmentStatus.Rejected, "rejected"));

    public static readonly EnumNames<CountStatus> CountStatuses = new(
        (CountStatus.Counting, "counting"), (CountStatus.Reconciled, "reconciled"), (CountStatus.Adjusted, "adjusted"),
        (CountStatus.Cancelled, "cancelled"));

    public static readonly EnumNames<TransferStatus> TransferStatuses = new(
        (TransferStatus.InTransit, "in_transit"), (TransferStatus.PartiallyReceived, "partially_received"),
        (TransferStatus.Received, "received"), (TransferStatus.Closing, "closing"), (TransferStatus.Closed, "closed"));

    public static readonly EnumNames<PeriodStatus> PeriodStatuses = new((PeriodStatus.Closed, "closed"), (PeriodStatus.Reopened, "reopened"));

    public static readonly EnumNames<RecalculationStatus> RecalculationStatuses = new(
        (RecalculationStatus.Pending, "pending"), (RecalculationStatus.Done, "done"), (RecalculationStatus.Failed, "failed"));

    public static string Of(MovementKind kind) => Kinds[kind];

    public static string Of(SerialStatus status) => SerialStatuses[status];

    public static string Of(ReservationStatus status) => ReservationStatuses[status];

    public static MovementKind ReadKind(string name) => Kinds.First(k => k.Value == name).Key;

    public static SerialStatus ReadSerialStatus(string name) => SerialStatuses.First(s => s.Value == name).Key;

    public static ReservationStatus ReadReservationStatus(string name) => ReservationStatuses.First(s => s.Value == name).Key;
}

/// <summary>Nombre estable de cada valor de una enumeración.</summary>
internal sealed class EnumNames<T>(params (T Value, string Name)[] pairs)
    where T : struct, Enum
{
    private readonly Dictionary<T, string> _names = pairs.ToDictionary(p => p.Value, p => p.Name);
    private readonly Dictionary<string, T> _values = pairs.ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);

    public IReadOnlyCollection<string> Names => _values.Keys;

    public string Of(T value) => _names[value];

    public T Read(string name) => _values[name];

    public T? TryRead(string? name) => name is not null && _values.TryGetValue(name, out var value) ? value : null;

    /// <summary>Para una restricción CHECK.</summary>
    public string SqlList => string.Join(", ", _values.Keys.Select(n => $"'{n}'"));
}
