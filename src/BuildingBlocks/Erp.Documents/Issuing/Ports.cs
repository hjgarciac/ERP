using System.Data.Common;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.SharedKernel.Results;
using Erp.SharedKernel.ValueObjects;

namespace Erp.Documents.Issuing;

/// <summary>
/// Consecutivos para el motor. Lo implementa el módulo de organización sobre su servicio de numeración; mismas reglas: la
/// serie se elige ANTES de la transacción y el número se toma DENTRO, al final, para bloquear la serie lo menos posible.
/// </summary>
public interface IDocumentNumbering
{
    Task<Result<NumberingChoice>> SelectAsync(string documentType, Guid branchId, string? pointOfSale, CancellationToken cancellationToken);

    /// <summary>Si la transacción se revierte, el número no se consume.</summary>
    Task<Result<AssignedNumber>> NextAsync(NumberingChoice choice, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>Fecha y hora de una sucursal, en su zona horaria. Lo implementa el módulo de organización.</summary>
public interface IBranchCalendar
{
    /// <returns><c>null</c> si la sucursal no existe.</returns>
    Task<BranchNow?> NowAsync(Guid branchId, CancellationToken cancellationToken);
}

public sealed record BranchNow(DateOnly Date, TimeOnly Time);

/// <summary>Serie elegida.</summary>
/// <param name="RuleSetId">Versión de las reglas de numeración que la eligió, si alguna.</param>
public sealed record NumberingChoice(Guid SeriesId, Guid? RuleSetId);

/// <summary>Monedas y tasas para el motor. Lo implementa el módulo de monedas.</summary>
public interface IDocumentCurrencies
{
    /// <summary>La moneda con los decimales y el redondeo del tenant; <c>null</c> si no existe.</summary>
    Task<DocumentCurrency?> FindAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Tasa vigente en esa fecha y hora (la última registrada hasta entonces): unidades de <paramref name="to"/> por una de
    /// <paramref name="from"/>.
    /// </summary>
    Task<Result<FixedRate>> GetRateAsync(
        string from, string to, DateOnly date, TimeOnly time, string rateType, CancellationToken cancellationToken);
}

/// <summary>Moneda con su redondeo de caja.</summary>
/// <param name="CashIncrement">Múltiplo al que se lleva el total a pagar; 0 = ninguno.</param>
public sealed record DocumentCurrency(Currency Currency, decimal CashIncrement = 0m);

/// <summary>
/// Efecto de emitir un documento en otro módulo (existencias, cartera...). Lo registra el módulo dueño del tipo de documento
/// usando los Contracts del otro módulo. Igual que ellos, en dos tiempos: <see cref="PrepareAsync"/> valida y lee ANTES de
/// la transacción; lo preparado se aplica DENTRO de ella, con su conexión. Si un efecto falla, se revierte todo: los demás
/// efectos, el consecutivo y el documento.
/// </summary>
public interface IDocumentEffect
{
    /// <summary>Si aplica a este documento.</summary>
    bool AppliesTo(Document document, DocumentTypeDefinition type);

    /// <summary>Valida y reúne lo que necesita; no cambia nada. El documento ya está calculado, aún sin número.</summary>
    Task<Result<IPreparedEffect>> PrepareAsync(Document document, CancellationToken cancellationToken);
}

/// <summary>Efecto ya validado, listo para aplicar en la transacción de emisión.</summary>
public interface IPreparedEffect
{
    /// <param name="document">El documento ya calculado; aún sin número (el consecutivo se toma al final).</param>
    /// <param name="transaction">Transacción abierta de la emisión, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result> ApplyAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Parte de un efecto preparado que necesita el número y la fecha definitivos (la cartera registra la partida con el número
/// impreso). Se aplica dentro de la misma transacción, después de tomar el consecutivo y antes de guardar el documento
/// emitido; si falla, se revierte todo igual que con <see cref="IPreparedEffect.ApplyAsync"/>.
/// </summary>
public interface INumberedEffect
{
    /// <param name="document">El documento ya numerado y marcado como emitido.</param>
    /// <param name="transaction">Transacción abierta de la emisión, con el tenant ya fijado.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    Task<Result> ApplyNumberedAsync(Document document, DbTransaction transaction, CancellationToken cancellationToken);
}

/// <summary>
/// Efecto de una transición de un documento ya emitido (anular, cancelar...) en otro módulo: soltar reservas, revertir
/// existencias... Igual que <see cref="IDocumentEffect"/>, en dos tiempos: se prepara antes de la transacción y se aplica
/// dentro de ella, junto con el cambio de estado. Si falla, el documento no cambia de estado.
/// </summary>
public interface IDocumentTransitionEffect
{
    /// <summary>Si aplica a esta transición de este documento (debe mirar el tipo: los efectos son de todos los módulos).</summary>
    bool AppliesTo(Document document, DocumentTypeDefinition type, DocumentTrack track, DocumentTransition transition);

    /// <summary>Valida y reúne lo que necesita; no cambia nada.</summary>
    Task<Result<IPreparedEffect>> PrepareAsync(Document document, DocumentTransition transition, CancellationToken cancellationToken);
}
