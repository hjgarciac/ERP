namespace Erp.Modules.Purchasing;

/// <summary>Permisos del módulo (contrato estable con los roles guardados y la UI). Se dan por sucursal.</summary>
public static class PurchasingPermissions
{
    public const string RequisitionRead = "purchasing.requisition.read";

    /// <summary>Crear, editar, emitir y eliminar borradores de solicitudes de compra.</summary>
    public const string RequisitionCreate = "purchasing.requisition.create";

    public const string OrderRead = "purchasing.order.read";

    /// <summary>Crear y emitir órdenes de compra (si las reglas lo piden, después de aprobarlas otra persona).</summary>
    public const string OrderCreate = "purchasing.order.create";

    /// <summary>Cerrar órdenes con pendiente o anular las que no recibieron nada (con motivo).</summary>
    public const string OrderClose = "purchasing.order.close";

    /// <summary>Aprobar órdenes que las reglas retienen, hasta el monto máximo de aprobación propio.</summary>
    public const string OrderApprove = "purchasing.order.approve";

    public const string ReceiptRead = "purchasing.receipt.read";

    /// <summary>Recibir mercancía contra una orden: da entrada al inventario.</summary>
    public const string ReceiptCreate = "purchasing.receipt.create";

    public const string InvoiceRead = "purchasing.invoice.read";

    /// <summary>Registrar facturas de proveedor contra recepciones o directas de servicios.</summary>
    public const string InvoiceCreate = "purchasing.invoice.create";

    public const string SupportDocumentRead = "purchasing.support_document.read";

    /// <summary>Registrar documentos soporte de compras a quien no expide factura.</summary>
    public const string SupportDocumentCreate = "purchasing.support_document.create";

    public const string ReturnRead = "purchasing.return.read";

    /// <summary>Devolver al proveedor mercancía recibida: sale del inventario.</summary>
    public const string ReturnCreate = "purchasing.return.create";

    public const string CreditNoteRead = "purchasing.credit_note.read";

    /// <summary>Registrar notas crédito del proveedor sobre sus facturas.</summary>
    public const string CreditNoteCreate = "purchasing.credit_note.create";

    public const string CertificateRead = "purchasing.certificate.read";

    /// <summary>Emitir comprobantes de retención a los proveedores.</summary>
    public const string CertificateCreate = "purchasing.certificate.create";

    /// <summary>Anular un comprobante de retención emitido, con motivo.</summary>
    public const string CertificateVoid = "purchasing.certificate.void";
}
