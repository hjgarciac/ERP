namespace Erp.Modules.Sales;

/// <summary>Permisos del módulo (contrato estable con los roles guardados y la UI). Se dan por sucursal.</summary>
public static class SalesPermissions
{
    public const string QuoteRead = "sales.quote.read";

    /// <summary>Crear, editar, emitir y eliminar borradores de cotización.</summary>
    public const string QuoteCreate = "sales.quote.create";

    public const string OrderRead = "sales.order.read";

    /// <summary>Crear y confirmar pedidos (reservan existencias), también desde una cotización.</summary>
    public const string OrderCreate = "sales.order.create";

    /// <summary>Cancelar pedidos confirmados (suelta sus reservas).</summary>
    public const string OrderCancel = "sales.order.cancel";

    public const string InvoiceRead = "sales.invoice.read";

    /// <summary>Crear y emitir facturas, directas o desde un pedido.</summary>
    public const string InvoiceCreate = "sales.invoice.create";

    /// <summary>Digitar un precio distinto al de la lista.</summary>
    public const string PriceOverride = "sales.price.override";

    /// <summary>Aprobar descuentos por encima del límite de quien emite (hasta el límite propio de descuento).</summary>
    public const string DiscountApprove = "sales.discount.approve";

    /// <summary>Aprobar ventas que superan el crédito disponible del cliente (hasta el límite propio de aprobación).</summary>
    public const string CreditApprove = "sales.credit.approve";
}
