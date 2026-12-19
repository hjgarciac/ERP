using Erp.Documents.Model;

namespace Erp.Documents.States;

/// <summary>Cómo se corrige un documento emitido según su estado fiscal.</summary>
public enum VoidDecision
{
    /// <summary>Aún no se transmitió al organismo fiscal: se anula internamente, con motivo.</summary>
    VoidAllowed = 1,

    /// <summary>Ya se transmitió o se validó: no se anula, se emite una nota crédito que lo reverse.</summary>
    CreditNoteRequired = 2,
}

/// <summary>
/// Decide si un documento emitido se puede anular o si solo admite nota crédito. Es lo que cambia de un país a otro (qué
/// estados fiscales cuentan como «transmitido»), así que lo reemplaza el paquete de país con <c>Replace</c>; el módulo dueño
/// del documento registra una política genérica configurable con <c>TryAdd</c>. Se consulta ANTES de la transacción.
/// </summary>
public interface IDocumentVoidPolicy
{
    Task<VoidDecision> DecideAsync(Document document, DocumentTypeDefinition type, CancellationToken cancellationToken);
}
