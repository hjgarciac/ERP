using Erp.Documents.Model;

namespace Erp.Modules.Sales.Application;

/// <summary>Cuánto de un pedido emitido se ha facturado: <c>none</c>, <c>partial</c> o <c>full</c>. Los demás documentos no lo llevan.</summary>
public static class OrderInvoicing
{
    public const string None = "none";
    public const string Partial = "partial";
    public const string Full = "full";

    internal static string? Of(IReadOnlyCollection<LinePending>? lines) =>
        lines is null || lines.Count == 0 ? null
        : lines.All(l => l.Pending <= 0m) ? Full
        : lines.Any(l => l.Linked > 0m) ? Partial
        : None;
}
