namespace Erp.Modules.Receivables.Contracts;

/// <summary>
/// Pagos aplicados a un documento por cobrar (factura, nota débito). No comprueba permisos: ya lo hizo quien llama. Lo
/// implementará el módulo de cartera (P23); mientras tanto, el módulo que lo necesita registra uno provisional con
/// <c>TryAdd</c> que dice que no hay pagos.
/// </summary>
public interface IInvoicePaymentsApi
{
    /// <summary>Lo aplicado hoy al documento; vacío si no tiene pagos o ya se desaplicaron todos.</summary>
    Task<AppliedPayments> GetAppliedAsync(Guid documentId, CancellationToken cancellationToken);
}

/// <summary>Pagos aplicados a un documento.</summary>
/// <param name="Total">Suma aplicada, en <paramref name="Currency"/> (la del documento).</param>
/// <param name="PaymentIds">Recibos que lo aplican: los que hay que desaplicar (quedan como saldo a favor) antes de anularlo.</param>
public sealed record AppliedPayments(decimal Total, string Currency, IReadOnlyList<Guid> PaymentIds)
{
    public static readonly AppliedPayments None = new(0m, string.Empty, []);

    public bool Any => PaymentIds.Count > 0 && Total != 0m;
}
