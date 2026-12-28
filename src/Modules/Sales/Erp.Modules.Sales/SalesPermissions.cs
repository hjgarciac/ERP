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

    /// <summary>Anular facturas emitidas no transmitidas, sin pagos ni notas (con motivo).</summary>
    public const string InvoiceVoid = "sales.invoice.void";

    public const string PosTicketRead = "sales.pos_ticket.read";

    /// <summary>Crear, editar, emitir y eliminar borradores de tiquetes de mostrador.</summary>
    public const string PosTicketCreate = "sales.pos_ticket.create";

    public const string PosTicketVoid = "sales.pos_ticket.void";

    public const string CreditNoteRead = "sales.credit_note.read";

    /// <summary>Crear y emitir notas crédito sobre facturas (devoluciones totales o parciales).</summary>
    public const string CreditNoteCreate = "sales.credit_note.create";

    public const string CreditNoteVoid = "sales.credit_note.void";

    public const string DebitNoteRead = "sales.debit_note.read";

    /// <summary>Crear y emitir notas débito (ajustes de precio u otros cargos).</summary>
    public const string DebitNoteCreate = "sales.debit_note.create";

    public const string DebitNoteVoid = "sales.debit_note.void";

    public const string ReturnRead = "sales.return.read";

    /// <summary>Recibir en el almacén la mercancía de una nota crédito.</summary>
    public const string ReturnCreate = "sales.return.create";

    /// <summary>Digitar un precio distinto al de la lista.</summary>
    public const string PriceOverride = "sales.price.override";

    /// <summary>Aprobar descuentos por encima del límite de quien emite (hasta el límite propio de descuento).</summary>
    public const string DiscountApprove = "sales.discount.approve";

    /// <summary>Aprobar ventas que superan el crédito disponible del cliente (hasta el límite propio de aprobación).</summary>
    public const string CreditApprove = "sales.credit.approve";

    /// <summary>Ver los porcentajes de comisión. Se da por empresa; el rol Vendedor no lo trae a propósito (ADR-0037).</summary>
    public const string CommissionRead = "sales.commission.read";

    /// <summary>Definir, terminar y anular porcentajes de comisión.</summary>
    public const string CommissionManage = "sales.commission.manage";
}
