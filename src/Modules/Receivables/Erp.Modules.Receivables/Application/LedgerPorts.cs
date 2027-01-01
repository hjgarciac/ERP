using System.Data.Common;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Receivables.Application;

/// <summary>Una partida leída (y bloqueada) dentro de la transacción.</summary>
/// <param name="DocumentCurrency">La del documento cuando el saldo se lleva en otra (indexado).</param>
internal sealed record ItemRow(
    Guid Id,
    Guid CompanyId,
    Guid BranchId,
    Guid PartyId,
    LedgerSide Side,
    LedgerNature Nature,
    string SourceType,
    Guid SourceId,
    string? Number,
    DateOnly DocumentDate,
    string Currency,
    decimal Amount,
    decimal Applied,
    string BaseCurrency,
    decimal BaseAmount,
    decimal BaseApplied,
    bool Cancelled,
    string? DocumentCurrency)
{
    public decimal Balance => Amount - Applied;

    public ItemBalance ToBalance() => new(Amount, Applied, BaseAmount, BaseApplied);

    /// <summary>La misma partida después de aplicarle esta porción (para encadenar varias en una transacción).</summary>
    public ItemRow After(decimal amount, decimal baseAmount) => this with { Applied = Applied + amount, BaseApplied = BaseApplied + baseAmount };
}

/// <summary>Una partida nueva.</summary>
internal sealed record NewItem(
    Guid Id,
    Guid CompanyId,
    Guid BranchId,
    Guid PartyId,
    LedgerSide Side,
    LedgerNature Nature,
    string SourceType,
    Guid SourceId,
    string? Number,
    DateOnly DocumentDate,
    DateOnly DueDate,
    string Currency,
    decimal Amount,
    string BaseCurrency,
    decimal BaseAmount,
    bool Indexed,
    string? DocumentCurrency,
    IReadOnlyList<LedgerInstallment> Installments);

/// <summary>Una aplicación vigente leída dentro de la transacción.</summary>
internal sealed record AllocationRow(
    Guid Id,
    Guid ChargeItemId,
    Guid CreditItemId,
    Guid? PaymentId,
    decimal ChargeAmount,
    decimal CreditAmount,
    decimal ChargeBase,
    decimal CreditBase,
    bool Automatic,
    bool Reversed);

internal sealed record NewPayment(
    Guid Id,
    PaymentKind Kind,
    Guid CompanyId,
    Guid BranchId,
    Guid PartyId,
    DateOnly PaymentDate,
    Guid SeriesId,
    long Number,
    string NumberText,
    string Currency,
    decimal Amount,
    string BaseCurrency,
    decimal Rate,
    Guid? RateId,
    decimal BaseAmount,
    Guid OpenItemId,
    Guid? TaxRuleSetId,
    string? Notes,
    Guid? CashSessionId);

internal sealed record NewPaymentLine(
    Guid Id, int LineNumber, string Method, string Currency, decimal Amount, decimal Rate, Guid? RateId, decimal PaymentAmount,
    decimal BaseAmount, string? Reference);

internal sealed record NewPaymentTax(Guid LineId, string TaxCode, string? RuleCode, decimal Rate, decimal TaxBase, decimal Amount, decimal BaseAmount);

internal sealed record NewRevaluationLine(
    Guid OpenItemId, Guid PartyId, LedgerSide Side, LedgerNature Nature, string Currency, decimal Balance, decimal Rate, Guid? RateId,
    decimal CarriedBase, decimal RevaluedBase, decimal Difference);


/// <summary>
/// Escritura de la cartera sobre una transacción abierta con el tenant fijado (la de la emisión de un documento o la de un
/// recibo). Las partidas que se van a tocar se bloquean primero, en orden de id, para no cruzarse con otra transacción.
/// </summary>
internal interface ILedgerWriter
{
    DateTimeOffset Now { get; }

    Guid UserId { get; }

    /// <summary>Bloquea y lee las partidas; las que no existen no vienen.</summary>
    Task<Dictionary<Guid, ItemRow>> LockItemsAsync(IEnumerable<Guid> ids);

    /// <summary>La partida de un documento, bloqueada; <c>null</c> si no tiene.</summary>
    Task<ItemRow?> LockBySourceAsync(Guid sourceId);

    Task InsertItemAsync(NewItem item);

    /// <summary>Registra la aplicación y descuenta de ambas partidas (que deben estar bloqueadas).</summary>
    Task<Guid> InsertAllocationAsync(ItemRow charge, ItemRow credit, AllocationAmounts amounts, DateOnly appliedOn, Guid? paymentId, bool automatic);

    /// <summary>Aplicaciones de una partida (como cargo o como abono), bloqueadas.</summary>
    Task<List<AllocationRow>> AllocationsOfAsync(Guid itemId, bool activeOnly);

    /// <summary>Partidas a las que esta se ha aplicado, sin bloquear nada: para bloquearlas antes que sus aplicaciones.</summary>
    Task<IReadOnlyList<Guid>> AllocationItemsAsync(Guid itemId);

    Task<AllocationRow?> LockAllocationAsync(Guid id);

    /// <summary>Desaplica: marca la aplicación y devuelve los importes a ambas partidas (que deben estar bloqueadas).</summary>
    Task ReverseAllocationAsync(AllocationRow allocation, DateOnly reversedOn, string? reason);

    Task CancelItemAsync(Guid itemId);

    /// <summary>
    /// El turno de caja abierto del usuario en esa sucursal, bloqueado contra su cierre; <c>null</c> si no tiene (o se acaba de cerrar).
    /// </summary>
    Task<Guid?> LockOwnCashSessionAsync(Guid branchId);

    Task InsertPaymentAsync(NewPayment payment, IReadOnlyList<NewPaymentLine> lines, IReadOnlyList<NewPaymentTax> taxes);

    /// <summary>Partidas en otra moneda que la de la empresa que estaban abiertas a la fecha, bloqueadas.</summary>
    Task<List<ItemRow>> LockForeignOpenItemsAsync(Guid companyId, DateOnly asOf);

    /// <summary>Lo aplicado (y no desaplicado) a cada partida hasta esa fecha, en su moneda y en libros.</summary>
    Task<Dictionary<Guid, (decimal Applied, decimal BaseApplied)>> AppliedAsOfAsync(IReadOnlyCollection<Guid> itemIds, DateOnly asOf);

    Task<bool> RevaluationExistsAsync(Guid companyId, DateOnly asOf);

    /// <summary>Candado de las revaluaciones de una empresa hasta el fin de la transacción.</summary>
    Task LockCompanyAsync(Guid companyId);

    Task InsertRevaluationAsync(
        Guid id, Guid companyId, bool isReversal, DateOnly postingDate, Guid? reversesId, string baseCurrency, IReadOnlyList<NewRevaluationLine> lines);
}

/// <summary>Abre escritores de cartera: sobre la transacción de otro módulo o en una propia.</summary>
internal interface ILedgerWriters
{
    /// <summary>Sobre la transacción de quien emite (efectos de documentos).</summary>
    ILedgerWriter On(DbTransaction transaction, CancellationToken cancellationToken);

    /// <summary>En una transacción propia: se confirma si el resultado es correcto y se revierte si no.</summary>
    Task<Result<T>> InTransactionAsync<T>(Func<ILedgerWriter, DbTransaction, Task<Result<T>>> work, CancellationToken cancellationToken);
}
