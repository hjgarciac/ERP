using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Parameters;
using Erp.Documents.States;
using Erp.Modules.Purchasing.Contracts;

namespace Erp.Modules.Purchasing.Application;

/// <summary>Parámetros del módulo.</summary>
internal static class PurchasingParameters
{
    /// <summary>
    /// Cuánto puede superar la cantidad facturada a la recibida (sin facturar), en porcentaje de lo recibido. 0 = nada.
    /// </summary>
    public static readonly Parameter<decimal> QuantityTolerance =
        ParameterDefinition.DecimalNumber("purchasing.match.quantity_tolerance_percent", 0m, ParameterLevel.Company, 0m, 100m);

    /// <summary>Cuánto puede superar el precio facturado al pactado en la orden, en porcentaje del pactado. 0 = nada.</summary>
    public static readonly Parameter<decimal> PriceTolerance =
        ParameterDefinition.DecimalNumber("purchasing.match.price_tolerance_percent", 0m, ParameterLevel.Company, 0m, 100m);

    public static readonly ParameterDefinition[] All = [QuantityTolerance, PriceTolerance];
}

/// <summary>Permiso de cada acción según el tipo de documento.</summary>
internal static class PurchasingAccess
{
    /// <summary>Recurso aprobable (segregación de funciones) de las órdenes.</summary>
    public const string ApprovableOrder = "purchasing.order";

    public static string ReadPermission(string type) => type switch
    {
        PurchasingDocumentTypes.Requisition => PurchasingPermissions.RequisitionRead,
        PurchasingDocumentTypes.Order => PurchasingPermissions.OrderRead,
        PurchasingDocumentTypes.Receipt => PurchasingPermissions.ReceiptRead,
        PurchasingDocumentTypes.Return => PurchasingPermissions.ReturnRead,
        PurchasingDocumentTypes.CreditNote => PurchasingPermissions.CreditNoteRead,
        PurchasingDocumentTypes.SupportDocument => PurchasingPermissions.SupportDocumentRead,
        _ => PurchasingPermissions.InvoiceRead,
    };

    public static string CreatePermission(string type) => type switch
    {
        PurchasingDocumentTypes.Requisition => PurchasingPermissions.RequisitionCreate,
        PurchasingDocumentTypes.Order => PurchasingPermissions.OrderCreate,
        PurchasingDocumentTypes.Receipt => PurchasingPermissions.ReceiptCreate,
        PurchasingDocumentTypes.Return => PurchasingPermissions.ReturnCreate,
        PurchasingDocumentTypes.CreditNote => PurchasingPermissions.CreditNoteCreate,
        PurchasingDocumentTypes.SupportDocument => PurchasingPermissions.SupportDocumentCreate,
        _ => PurchasingPermissions.InvoiceCreate,
    };

    public static DataScopeRef Branch(Guid branchId) => new(DataScopeKind.Branch, branchId);
}

internal static class PurchasingTypes
{
    public static bool Owns(DocumentTypeDefinition type) => Owns(type.Code);

    public static bool Owns(string type) => PurchasingDocumentTypes.All.Contains(type, StringComparer.Ordinal);
}

/// <summary>Estados y acciones propios de compras.</summary>
internal static class PurchasingStates
{
    /// <summary>Orden cerrada: lo que faltaba ya no se espera (lo recibido se queda).</summary>
    public const string Closed = "closed";

    public const string Close = "close";

    /// <summary>Orden anulada antes de recibir nada.</summary>
    public const string Cancelled = "cancelled";

    public const string Cancel = "cancel";
}
