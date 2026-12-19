using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.States;
using Erp.Modules.Sales.Application;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Sales.Infrastructure;

internal sealed class SalesEngine(DocumentEngine<SalesDbContext> engine) : ISalesEngine
{
    public Result<Document> CreateDraft(string documentType, DocumentHeader header) => engine.CreateDraft(documentType, header);

    public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) => engine.FindAsync(id, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => engine.SaveAsync(cancellationToken);

    public Task<Result> DeleteDraftAsync(Document document, CancellationToken cancellationToken) =>
        engine.DeleteDraftAsync(document, cancellationToken);

    public Result<DocumentLink> Link(Document target, Guid lineId, Document source, Guid sourceLineId, string kind, decimal quantityBase) =>
        engine.Link(target, lineId, source, sourceLineId, kind, quantityBase);

    public Task<IReadOnlyList<LinePending>> GetPendingAsync(Guid sourceDocumentId, string kind, CancellationToken cancellationToken) =>
        engine.GetPendingAsync(sourceDocumentId, kind, cancellationToken);

    public async Task<Result> RecalculateAsync(Document document, CancellationToken cancellationToken)
    {
        var calculated = await engine.RecalculateAsync(document, cancellationToken);
        return calculated.IsSuccess ? Result.Success() : Result.Failure(calculated.Error);
    }

    public Task<Result<Document>> IssueAsync(Guid id, uint? expectedVersion, CancellationToken cancellationToken) =>
        engine.IssueAsync(id, expectedVersion, cancellationToken);

    public Task<Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, uint? expectedVersion, CancellationToken cancellationToken) =>
        engine.TransitionAsync(id, track, transition, reason, expectedVersion, cancellationToken);
}
