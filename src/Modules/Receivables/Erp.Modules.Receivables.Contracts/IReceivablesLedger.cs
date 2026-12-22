using System.Data.Common;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Contracts;

/// <summary>
/// Libro de cartera: los módulos que emiten documentos por cobrar o por pagar registran aquí su partida, DENTRO de la
/// transacción de emisión (igual que las existencias): si la emisión se revierte, la partida tampoco existe. No comprueba
/// permisos: ya lo hizo quien emite.
/// </summary>
public interface IReceivablesLedger
{
    /// <summary>
    /// Registra la partida de un documento emitido. Una partida de abono que <see cref="LedgerEntry.Settles"/> otro documento
    /// (nota crédito de una factura) se aplica de una vez a lo que este deba; lo que sobre queda como saldo a favor.
    /// </summary>
    Task<Result> RegisterAsync(LedgerEntry entry, DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>
    /// Anula la partida de un documento que se anula. Deshace las aplicaciones automáticas (de una nota a su factura); si tiene
    /// pagos aplicados falla con <c>receivables.item.has_applications</c>: primero hay que desaplicarlos. Sin partida, no hace nada.
    /// </summary>
    Task<Result> CancelAsync(Guid sourceId, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>De qué lado de la cartera está una partida.</summary>
public enum LedgerSide
{
    /// <summary>Por cobrar (clientes).</summary>
    Receivable = 1,

    /// <summary>Por pagar (proveedores).</summary>
    Payable = 2,
}

/// <summary>Si la partida aumenta lo que se debe o lo disminuye.</summary>
public enum LedgerNature
{
    /// <summary>Factura, nota débito: aumenta el saldo.</summary>
    Charge = 1,

    /// <summary>Pago, nota crédito, anticipo: disminuye el saldo; mientras no se aplique es saldo a favor.</summary>
    Credit = 2,
}

/// <summary>Vencimiento de una partida, en su moneda.</summary>
public sealed record LedgerInstallment(int Number, DateOnly DueDate, decimal Amount);

/// <summary>Partida de un documento emitido.</summary>
/// <param name="SourceId">Documento de origen (único: un documento tiene a lo sumo una partida).</param>
/// <param name="SourceType">Tipo del documento (<c>modulo.tipo</c>).</param>
/// <param name="Number">Número impreso.</param>
/// <param name="Currency">Moneda del documento (ISO 4217).</param>
/// <param name="Amount">Lo que se cobra o se paga (total menos retenciones), positivo.</param>
/// <param name="BaseCurrency">Moneda de la empresa.</param>
/// <param name="BaseAmount">El mismo importe en la moneda de la empresa, con la tasa del documento.</param>
/// <param name="Installments">Vencimientos; deben sumar <paramref name="Amount"/>. Vacío = vence en la fecha del documento.</param>
public sealed record LedgerEntry(
    Guid SourceId,
    string SourceType,
    string? Number,
    LedgerSide Side,
    LedgerNature Nature,
    Guid CompanyId,
    Guid BranchId,
    Guid PartyId,
    DateOnly DocumentDate,
    string Currency,
    decimal Amount,
    string BaseCurrency,
    decimal BaseAmount,
    IReadOnlyList<LedgerInstallment> Installments)
{
    /// <summary>Documento que esta partida de abono corrige (la factura de una nota crédito), si lo hay.</summary>
    public Guid? Settles { get; init; }

    /// <summary>
    /// Moneda de referencia del documento (escenario bimonetario). Si el tenant usa la política de saldo indexado, la partida se
    /// lleva en esta moneda.
    /// </summary>
    public string? ReferenceCurrency { get; init; }

    /// <summary>Lo que se cobra expresado en la moneda de referencia.</summary>
    public decimal? ReferenceAmount { get; init; }
}
