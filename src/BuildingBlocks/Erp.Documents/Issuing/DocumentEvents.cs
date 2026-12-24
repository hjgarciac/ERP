using Erp.BuildingBlocks.Messaging;

namespace Erp.Documents.Issuing;

/// <summary>Se emitió un documento: ya tiene número, importes, tasa y versión de reglas definitivos.</summary>
/// <param name="DocumentId">Documento.</param>
/// <param name="Store">Esquema del módulo que lo guarda (para leerlo por su motor).</param>
/// <param name="DocumentType">Tipo (<c>modulo.tipo</c>).</param>
/// <param name="Number">Número impreso; <c>null</c> si el tipo no se numera.</param>
/// <param name="CompanyId">Empresa.</param>
/// <param name="BranchId">Sucursal.</param>
/// <param name="PartyId">Tercero, si lo hay.</param>
/// <param name="DocumentDate">Fecha del documento.</param>
/// <param name="CurrencyCode">Moneda.</param>
/// <param name="Total">Total del documento.</param>
/// <param name="FiscalStatus">Estado fiscal con que quedó.</param>
public sealed record DocumentIssued(
    Guid DocumentId,
    string Store,
    string DocumentType,
    string? Number,
    Guid CompanyId,
    Guid BranchId,
    Guid? PartyId,
    DateOnly DocumentDate,
    string CurrencyCode,
    decimal Total,
    string FiscalStatus) : IIntegrationEvent;

/// <summary>
/// Se emitió un documento que hay que comunicar al organismo fiscal. Va aparte de <see cref="DocumentIssued"/> para que un fallo
/// de otro consumidor (el PDF, por ejemplo) no retrase la transmisión, ni al revés.
/// </summary>
/// <param name="Store">Esquema del módulo que lo guarda.</param>
public sealed record FiscalDocumentIssued(Guid DocumentId, string Store) : IIntegrationEvent;

/// <summary>Un documento cambió de estado en alguna de sus pistas (anulación, estados fiscales...).</summary>
/// <param name="Track"><c>lifecycle</c> o <c>fiscal</c>.</param>
/// <param name="Transition">Acción.</param>
/// <param name="From">Estado anterior.</param>
/// <param name="To">Estado nuevo.</param>
/// <param name="Reason">Motivo, si la transición lo pide.</param>
public sealed record DocumentStatusChanged(
    Guid DocumentId, string Store, string DocumentType, string Track, string Transition, string From, string To, string? Reason)
    : IIntegrationEvent;
