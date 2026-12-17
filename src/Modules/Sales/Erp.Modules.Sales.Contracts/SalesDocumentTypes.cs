namespace Erp.Modules.Sales.Contracts;

/// <summary>Tipos de documento de ventas (<c>modulo.tipo</c>): viajan en <c>DocumentIssued</c> y en las fuentes de existencias.</summary>
public static class SalesDocumentTypes
{
    public const string Quote = "sales.quote";
    public const string Order = "sales.order";
    public const string Invoice = "sales.invoice";

    /// <summary>Esquema donde se guardan: el <c>Store</c> de los eventos de documentos.</summary>
    public const string Store = "sales";

    public static IReadOnlyList<string> All { get; } = [Quote, Order, Invoice];
}
