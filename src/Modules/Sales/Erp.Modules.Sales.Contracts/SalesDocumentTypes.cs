namespace Erp.Modules.Sales.Contracts;

/// <summary>Tipos de documento de ventas (<c>modulo.tipo</c>): viajan en <c>DocumentIssued</c> y en las fuentes de existencias.</summary>
public static class SalesDocumentTypes
{
    public const string Quote = "sales.quote";
    public const string Order = "sales.order";
    public const string Invoice = "sales.invoice";

    /// <summary>
    /// Venta de mostrador documentada con un tiquete en lugar de una factura, con su propia numeración. En lo demás, como una factura.
    /// </summary>
    public const string PosTicket = "sales.pos_ticket";

    /// <summary>Devuelve total o parcialmente líneas de una factura (o corrige su valor), con sus mismas reglas de impuestos.</summary>
    public const string CreditNote = "sales.credit_note";

    /// <summary>Cobra un ajuste de precio u otros cargos sobre una factura.</summary>
    public const string DebitNote = "sales.debit_note";

    /// <summary>Recepción en almacén de la mercancía que el cliente devuelve, contra una nota crédito.</summary>
    public const string Return = "sales.return";

    /// <summary>Esquema donde se guardan: el <c>Store</c> de los eventos de documentos.</summary>
    public const string Store = "sales";

    public static IReadOnlyList<string> All { get; } = [Quote, Order, Invoice, PosTicket, CreditNote, DebitNote, Return];

    /// <summary>Lo que cobra y entrega una venta: la factura o el tiquete que la reemplaza.</summary>
    public static bool IsBill(string type) => type is Invoice or PosTicket;
}
