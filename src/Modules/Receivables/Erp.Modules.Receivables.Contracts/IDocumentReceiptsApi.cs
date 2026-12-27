using System.Data.Common;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Contracts;

/// <summary>
/// Cobrar un documento en el mismo acto de emitirlo (venta de contado): el recibo nace DENTRO de la transacción de emisión, así que
/// o quedan los dos o no queda ninguno. A diferencia de <see cref="IReceivablesLedger"/>, sí comprueba el permiso de registrar
/// recibos: emitir no da derecho a cobrar.
/// </summary>
public interface IDocumentReceiptsApi
{
    /// <summary>
    /// Antes de abrir la transacción: permiso, cliente, medios de pago, tasas, impuestos sobre el pago y serie del recibo. Lo recibido
    /// debe sumar exactamente <see cref="DocumentReceipt.Amount"/>; si no, falla con <c>receivables.payment.total_mismatch</c>.
    /// </summary>
    Task<Result<IPreparedReceipt>> PrepareAsync(DocumentReceipt receipt, CancellationToken cancellationToken);
}

/// <summary>Un cobro listo para registrarse. Sirve para una sola transacción.</summary>
public interface IPreparedReceipt
{
    /// <summary>
    /// Toma el turno de caja del cajero. Va antes del consecutivo del documento: si el turno se está cerrando, espera sin tener
    /// frenados a los demás que emiten con esa serie.
    /// </summary>
    Task<Result> TakeCashSessionAsync(DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Registra el recibo y salda el documento. Va después de <see cref="IReceivablesLedger.RegisterAsync"/>, en la misma transacción.
    /// </summary>
    /// <param name="documentId">El documento que se cobra (<see cref="LedgerEntry.SourceId"/>).</param>
    /// <param name="transaction">La misma de <see cref="TakeCashSessionAsync"/>.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result<CollectedReceipt>> CollectAsync(Guid documentId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Lo que paga el cliente por un documento que se está emitiendo.</summary>
/// <param name="Currency">Moneda del documento.</param>
/// <param name="Amount">Todo lo que se cobra por él, en su moneda (total menos retenciones), sin impuestos sobre el pago.</param>
/// <param name="Payments">Medios de pago, ya descontado el vuelto.</param>
public sealed record DocumentReceipt(Guid BranchId, Guid PartyId, string Currency, decimal Amount, IReadOnlyList<CollectedPayment> Payments);

/// <summary>Un medio de pago.</summary>
/// <param name="Currency"><c>null</c> = la del documento. Otra moneda es un pago en divisa.</param>
/// <param name="Rate">Tasa pactada (unidades de la moneda del documento por una de la del pago); <c>null</c> = la registrada.</param>
public sealed record CollectedPayment(string Method, decimal Amount, string? Currency = null, decimal? Rate = null, string? Reference = null);

/// <summary>El recibo que quedó.</summary>
/// <param name="Number">Número impreso.</param>
public sealed record CollectedReceipt(Guid Id, string Number);
