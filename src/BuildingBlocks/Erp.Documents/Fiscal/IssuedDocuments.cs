using System.Runtime.CompilerServices;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Fiscal;

/// <summary>Dice qué documento corrige otro. Lo registra el módulo dueño de las notas.</summary>
public interface ICorrectedDocumentSource
{
    /// <summary>Busca el documento que corrige <paramref name="documentId"/>.</summary>
    /// <returns>El documento corregido, del mismo módulo; <c>null</c> si no corrige ninguno o no es de este módulo.</returns>
    Task<Guid?> FindCorrectedAsync(Guid documentId, CancellationToken cancellationToken);
}

/// <summary>
/// Documentos emitidos de cualquier módulo, para el proceso que los comunica al organismo fiscal. El módulo se identifica por su
/// esquema, que viaja en los eventos de emisión. No comprueba permisos: es para procesos del worker y para quien ya los comprobó.
/// </summary>
public sealed class IssuedDocuments
{
    private readonly DocumentStores _stores;
    private readonly IEnumerable<ICorrectedDocumentSource> _corrections;

    internal IssuedDocuments(DocumentStores stores, IEnumerable<ICorrectedDocumentSource> corrections) =>
        (_stores, _corrections) = (stores, corrections);

    /// <summary>Un documento ya emitido.</summary>
    /// <returns><c>null</c> si no existe o sigue en borrador.</returns>
    public async Task<Document?> FindAsync(string store, Guid id, CancellationToken cancellationToken) =>
        await Store(store).FindAsync(id, cancellationToken) is { IsEditable: false } document ? document : null;

    /// <summary>Como <see cref="FindAsync"/>, pero sin sus líneas ni sus impuestos: llegan vacíos aunque los tenga.</summary>
    public async Task<Document?> FindHeaderAsync(string store, Guid id, CancellationToken cancellationToken) =>
        await Store(store).FindHeaderAsync(id, cancellationToken) is { IsEditable: false } document ? document : null;

    /// <summary>El documento que este corrige; <c>null</c> si no corrige ninguno.</summary>
    public async Task<Document?> FindCorrectedAsync(string store, Guid id, CancellationToken cancellationToken)
    {
        foreach (var source in _corrections)
        {
            if (await source.FindCorrectedAsync(id, cancellationToken) is { } corrected)
            {
                return await FindAsync(store, corrected, cancellationToken);
            }
        }

        return null;
    }

    /// <summary>Como <see cref="FindCorrectedAsync(string, Guid, CancellationToken)"/>, sin saber de qué módulo es.</summary>
    public async Task<Document?> FindCorrectedAsync(Guid id, CancellationToken cancellationToken)
    {
        foreach (var source in _corrections)
        {
            if (await source.FindCorrectedAsync(id, cancellationToken) is not { } corrected)
            {
                continue;
            }

            foreach (var store in _stores.All)
            {
                if (await store.FindAsync(corrected, cancellationToken) is { IsEditable: false } document)
                {
                    return document;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Los de una empresa con fecha entre esos días, de todos los módulos, anulados incluidos. Llegan mes por mes: un año de documentos
    /// no se carga de una vez.
    /// </summary>
    /// <param name="documentTypes">Tipos de documento; <c>null</c> = todos.</param>
    public async IAsyncEnumerable<Document> ListAsync(
        Guid companyId,
        IReadOnlyCollection<string>? documentTypes,
        DateOnly from,
        DateOnly to,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var start = from; start <= to;)
        {
            var next = new DateOnly(start.Year, start.Month, 1).AddMonths(1);
            var end = next <= to ? next.AddDays(-1) : to;
            foreach (var store in _stores.All)
            {
                foreach (var document in await store.ListIssuedAsync(companyId, documentTypes, start, end, cancellationToken))
                {
                    yield return document;
                }
            }

            start = next;
        }
    }

    /// <summary>Aplica una transición fiscal. Repetirla cuando ya se aplicó no hace nada.</summary>
    public Task<Result> MoveAsync(string store, Guid id, string transition, string? reason, CancellationToken cancellationToken) =>
        Store(store).MoveFiscalAsync(id, transition, reason, cancellationToken);

    /// <summary>Deja un rechazado como recién emitido, para volver a transmitirlo con el mismo número.</summary>
    public Task<Result> ReopenAsync(string store, Guid id, CancellationToken cancellationToken) =>
        Store(store).ReopenFiscalAsync(id, cancellationToken);

    private IDocumentStore Store(string store) =>
        _stores.Find(store) ?? throw new InvalidOperationException($"No hay motor de documentos para el esquema '{store}'.");
}
