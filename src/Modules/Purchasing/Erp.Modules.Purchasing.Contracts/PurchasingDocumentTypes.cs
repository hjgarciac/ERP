namespace Erp.Modules.Purchasing.Contracts;

/// <summary>Tipos de documento de compras (<c>modulo.tipo</c>): viajan en <c>DocumentIssued</c> y en las fuentes de existencias.</summary>
public static class PurchasingDocumentTypes
{
    /// <summary>Solicitud interna de compra (opcional): qué se necesita, sin proveedor ni precio obligatorios.</summary>
    public const string Requisition = "purchasing.requisition";

    /// <summary>Orden de compra al proveedor; según las reglas, necesita aprobación para emitirse.</summary>
    public const string Order = "purchasing.order";

    /// <summary>Recepción total o parcial de una orden: da entrada a inventario.</summary>
    public const string Receipt = "purchasing.receipt";

    /// <summary>Factura del proveedor contra recepciones (conciliación de 3 vías) o directa, solo de servicios.</summary>
    public const string Invoice = "purchasing.invoice";

    /// <summary>
    /// Documento con el que la empresa soporta una compra a quien no expide factura: lo numera ella. En lo demás, como una factura.
    /// </summary>
    public const string SupportDocument = "purchasing.support_document";

    /// <summary>Devolución al proveedor de mercancía recibida: sale de inventario.</summary>
    public const string Return = "purchasing.return";

    /// <summary>Nota crédito del proveedor sobre una factura suya (devolución o rebaja de valor).</summary>
    public const string CreditNote = "purchasing.credit_note";

    /// <summary>
    /// Comprobante que se entrega al proveedor por lo retenido en sus facturas. No es una compra: no está en <see cref="All"/>.
    /// </summary>
    public const string WithholdingCertificate = "purchasing.withholding_certificate";

    /// <summary>Esquema donde se guardan: el <c>Store</c> de los eventos de documentos.</summary>
    public const string Store = "purchasing";

    public static IReadOnlyList<string> All { get; } = [Requisition, Order, Receipt, Invoice, SupportDocument, Return, CreditNote];

    /// <summary>Documentos en los que se practican retenciones al proveedor; la nota las devuelve.</summary>
    public static IReadOnlyList<string> Withheld { get; } = [Invoice, SupportDocument, CreditNote];

    /// <summary>Lo que hace deber al proveedor: su factura o el documento que la reemplaza.</summary>
    public static bool IsBill(string type) => type is Invoice or SupportDocument;
}
