using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Model;

/// <summary>Para qué se vincula: cada clase lleva su propio pendiente.</summary>
public static class DocumentLinkKinds
{
    /// <summary>Se factura lo pedido o lo recibido.</summary>
    public const string Invoice = "invoice";

    /// <summary>Se entrega o se recibe lo pedido.</summary>
    public const string Fulfill = "fulfill";

    /// <summary>Se devuelve lo facturado o lo recibido.</summary>
    public const string Return = "return";

    /// <summary>Se convierte en otro documento (cotización → pedido).</summary>
    public const string Convert = "convert";
}

/// <summary>
/// Línea de un documento (destino) que viene de la línea de otro (origen), con la cantidad en unidad base. Con ellos se sabe
/// cuánto falta por facturar, recibir o devolver. Pertenece al destino: se crea en su borrador y queda inmutable al emitirlo.
/// Solo cuentan los destinos emitidos y no anulados.
/// </summary>
public sealed class DocumentLink : TenantOwnedEntity<Guid>
{
    public const int KindMaxLength = 20;

    private DocumentLink(Guid id)
        : base(id)
    {
    }

    /// <summary>Documento destino, dueño del vínculo.</summary>
    public Guid DocumentId { get; private set; }

    public Guid LineId { get; private set; }

    public Guid SourceDocumentId { get; private set; }

    public Guid SourceLineId { get; private set; }

    public string Kind { get; private set; } = string.Empty;

    /// <summary>En la unidad base del producto, para no depender de la unidad de cada documento.</summary>
    public decimal QuantityBase { get; private set; }

    /// <summary>Vincula una línea del borrador <paramref name="target"/> con una del documento <paramref name="source"/>.</summary>
    public static Result<DocumentLink> Create(Document target, Guid lineId, Document source, Guid sourceLineId, string kind, decimal quantityBase)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        if (!target.IsEditable)
        {
            return Result.Failure<DocumentLink>(DocumentErrors.NotEditable.With("status", target.Status));
        }

        if (source.IsEditable || source.IsVoided || source.Lines.All(l => l.Id != sourceLineId || l.Kind != DocumentLineKind.Item))
        {
            return Result.Failure<DocumentLink>(DocumentErrors.LinkSourceInvalid);
        }

        if (target.Lines.All(l => l.Id != lineId || l.Kind != DocumentLineKind.Item))
        {
            return Result.Failure<DocumentLink>(DocumentErrors.LineNotFound);
        }

        if (quantityBase <= 0 || !Decimals.Fit(quantityBase, 6))
        {
            return Result.Failure<DocumentLink>(DocumentErrors.LinkQuantityInvalid);
        }

        return Result.Success(new DocumentLink(Guid.CreateVersion7())
        {
            DocumentId = target.Id,
            LineId = lineId,
            SourceDocumentId = source.Id,
            SourceLineId = sourceLineId,
            Kind = kind.Length <= KindMaxLength ? kind : throw new ArgumentException("Clase de vínculo demasiado larga.", nameof(kind)),
            QuantityBase = quantityBase,
        });
    }
}

/// <summary>Cuánto queda de una línea del origen para una clase de vínculo.</summary>
/// <param name="Ordered">Cantidad base de la línea de origen.</param>
/// <param name="Linked">Lo ya vinculado por documentos emitidos y no anulados.</param>
public sealed record LinePending(Guid SourceLineId, int LineNumber, decimal Ordered, decimal Linked)
{
    public decimal Pending => Ordered - Linked;
}
