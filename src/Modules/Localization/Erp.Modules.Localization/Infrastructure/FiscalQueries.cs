using System.Linq.Expressions;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Pagination;
using Erp.BuildingBlocks.Persistence;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>Una conexión con la versión que hay que devolver al cambiarla.</summary>
internal sealed record ConnectionView(CompanyFiscalConnection Connection, uint RowVersion);

/// <summary>Filtro de la bandeja. Lo que venga vacío no filtra.</summary>
/// <param name="Status">Uno de <see cref="FiscalSubmissionStates"/> o <see cref="Contingency"/>.</param>
internal sealed record FiscalDocumentFilter(
    Guid? CompanyId, Guid? BranchId, Guid? DocumentId, string? DocumentType, string? Number, string? Status, string? Provider,
    FiscalEnvironment? Environment)
{
    /// <summary>En contingencia y todavía sin resultado.</summary>
    public const string Contingency = "contingency";
}

/// <summary>Una transmisión con su conexión, sin el contenido enviado.</summary>
internal sealed class FiscalDocumentRow
{
    public Guid Id { get; init; }

    public Guid CompanyId { get; init; }

    public Guid? BranchId { get; init; }

    public string Store { get; init; } = string.Empty;

    public Guid DocumentId { get; init; }

    public string DocumentType { get; init; } = string.Empty;

    public string? Number { get; init; }

    public DateTimeOffset IssuedAt { get; init; }

    public int Round { get; init; }

    public string Status { get; init; } = string.Empty;

    public bool InContingency { get; init; }

    public int Attempts { get; init; }

    public DateTimeOffset? NextAttemptAt { get; init; }

    public DateTimeOffset? FailingSince { get; init; }

    public string? TrackingId { get; init; }

    public string? UniqueCode { get; init; }

    public string? ControlNumber { get; init; }

    public string? Messages { get; init; }

    public string? ErrorCode { get; init; }

    public DateTimeOffset? SettledAt { get; init; }

    public bool HasPayload { get; init; }

    public bool HasReceipt { get; init; }

    public string? Provider { get; init; }

    public FiscalEnvironment? Environment { get; init; }
}

/// <summary>Lo que se transmitió o lo que devolvió el proveedor, tal cual.</summary>
internal sealed record ExactContent(string ContentType, byte[] Content);

/// <summary>Lecturas para las pantallas, siempre dentro de lo que el usuario puede ver.</summary>
internal sealed class FiscalQueries(LocalizationDbContext db, IAccessControl access)
{
    /// <summary>Los que caben en el detalle de un documento.</summary>
    private const int MaxDeliveries = 20;

    private static readonly Keyset<FiscalDocumentRow> Newest = Keyset.For<FiscalDocumentRow>().Unique(r => r.Id, descending: true);

    /// <summary>De la más nueva a la más vieja. El permiso sobre la empresa lo comprueba la ruta.</summary>
    public Task<IReadOnlyList<ConnectionView>> ListConnectionsAsync(Guid companyId, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<ConnectionView>>(
            async ct =>
            {
                // Con seguimiento: la versión (xmin) es una propiedad sombra.
                var found = await db.FiscalConnections.Where(c => c.CompanyId == companyId).OrderByDescending(c => c.Id).ToListAsync(ct);
                return [.. found.Select(c => new ConnectionView(c, db.GetVersion(c)))];
            },
            cancellationToken);

    /// <summary>Una conexión de la empresa, con su versión.</summary>
    /// <returns><c>null</c> si no existe o es de otra empresa.</returns>
    public Task<ConnectionView?> FindConnectionAsync(Guid companyId, Guid id, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct => await db.FiscalConnections.FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == companyId, ct) is { } found
                ? new ConnectionView(found, db.GetVersion(found))
                : null,
            cancellationToken);

    /// <summary>La última transmisión de cada documento, primero la más reciente.</summary>
    public async Task<CursorPage<FiscalDocumentRow>> ListDocumentsAsync(
        FiscalDocumentFilter filter, PageRequest page, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(FiscalPermissions.DocumentRead, DataScopeKind.Branch, cancellationToken);
        var submissions = db.FiscalSubmissions.AsNoTracking()
            .WhereInScope(allowed, s => s.BranchId)
            .Where(s => !db.FiscalSubmissions.Any(later => later.DocumentId == s.DocumentId && later.Round > s.Round));
        submissions = When(submissions, filter.CompanyId is not null, s => s.CompanyId == filter.CompanyId);
        submissions = When(submissions, filter.BranchId is not null, s => s.BranchId == filter.BranchId);
        submissions = When(submissions, filter.DocumentId is not null, s => s.DocumentId == filter.DocumentId);
        submissions = When(submissions, filter.DocumentType is not null, s => s.DocumentType == filter.DocumentType);
        if (filter.Number is { } number)
        {
            var pattern = "%" + number.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            submissions = submissions.Where(s => s.Number != null && EF.Functions.ILike(s.Number, pattern, "\\"));
        }

        submissions = filter.Status == FiscalDocumentFilter.Contingency
            ? submissions.Where(s => s.InContingency && s.SettledAt == null)
            : When(submissions, filter.Status is not null, s => s.Status == filter.Status);
        var rows = Rows(submissions);
        rows = When(rows, filter.Provider is not null, r => r.Provider == filter.Provider);
        rows = When(rows, filter.Environment is not null, r => r.Environment == filter.Environment);
        return await db.ExecuteInTenantTransactionAsync(ct => rows.ToCursorPageAsync(Newest, page, ct), cancellationToken);
    }

    /// <summary>Todas las rondas del documento de esa transmisión, de la última a la primera; vacío si no existe o no la puede ver.</summary>
    public async Task<IReadOnlyList<FiscalDocumentRow>> ListRoundsAsync(Guid id, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(FiscalPermissions.DocumentRead, DataScopeKind.Branch, cancellationToken);
        var visible = db.FiscalSubmissions.AsNoTracking().WhereInScope(allowed, s => s.BranchId);
        var rounds = Rows(visible.Where(s => visible.Any(asked => asked.Id == id && asked.DocumentId == s.DocumentId)));
        return await db.ExecuteInTenantTransactionAsync(ct => rounds.OrderByDescending(r => r.Round).ToListAsync(ct), cancellationToken);
    }

    /// <summary>Proveedores con los que se ha transmitido algún documento que el usuario puede ver: las opciones del filtro.</summary>
    public async Task<IReadOnlyList<string>> ListUsedProvidersAsync(CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(FiscalPermissions.DocumentRead, DataScopeKind.Branch, cancellationToken);
        var visible = db.FiscalSubmissions.AsNoTracking().WhereInScope(allowed, s => s.BranchId);
        return await db.ExecuteInTenantTransactionAsync(
            ct => db.FiscalConnections.AsNoTracking()
                .Where(c => c.ActivatedAt != null && visible.Any(s => s.ConnectionId == c.Id))
                .Select(c => c.Provider).Distinct().OrderBy(p => p).ToListAsync(ct),
            cancellationToken);
    }

    public Task<ExactContent?> FindPayloadAsync(Guid id, CancellationToken cancellationToken) =>
        FindContentAsync(
            id, found => found.Where(s => s.Payload != null).Select(s => new ExactContent(s.PayloadType!, s.Payload!)), cancellationToken);

    public Task<ExactContent?> FindReceiptAsync(Guid id, CancellationToken cancellationToken) =>
        FindContentAsync(
            id, found => found.Where(s => s.Receipt != null).Select(s => new ExactContent(s.ReceiptType!, s.Receipt!)), cancellationToken);

    /// <summary>Envíos de un documento que el usuario ya pudo ver, del último al primero.</summary>
    public async Task<IReadOnlyList<FiscalDelivery>> ListDeliveriesAsync(Guid documentId, CancellationToken cancellationToken) =>
        await db.ExecuteInTenantTransactionAsync(
            ct => db.FiscalDeliveries.AsNoTracking()
                .Where(d => d.DocumentId == documentId && d.Status != FiscalDeliveryStates.NotRequired)
                .OrderByDescending(d => d.Id).Take(MaxDeliveries).ToListAsync(ct),
            cancellationToken);

    private async Task<ExactContent?> FindContentAsync(
        Guid id, Func<IQueryable<FiscalSubmission>, IQueryable<ExactContent>> select, CancellationToken cancellationToken)
    {
        var allowed = await access.GetAllowedScopesAsync(FiscalPermissions.DocumentRead, DataScopeKind.Branch, cancellationToken);
        var found = select(db.FiscalSubmissions.AsNoTracking().WhereInScope(allowed, s => s.BranchId).Where(s => s.Id == id));
        return await db.ExecuteInTenantTransactionAsync(ct => found.FirstOrDefaultAsync(ct), cancellationToken);
    }

    private IQueryable<FiscalDocumentRow> Rows(IQueryable<FiscalSubmission> submissions) =>
        from s in submissions
        join c in db.FiscalConnections on s.ConnectionId equals c.Id into used
        from c in used.DefaultIfEmpty()
        select new FiscalDocumentRow
        {
            Id = s.Id,
            CompanyId = s.CompanyId,
            BranchId = s.BranchId,
            Store = s.Store,
            DocumentId = s.DocumentId,
            DocumentType = s.DocumentType,
            Number = s.Number,
            IssuedAt = s.IssuedAt,
            Round = s.Round,
            Status = s.Status,
            InContingency = s.InContingency,
            Attempts = s.Attempts,
            NextAttemptAt = s.NextAttemptAt,
            FailingSince = s.FailingSince,
            TrackingId = s.TrackingId,
            UniqueCode = s.UniqueCode,
            ControlNumber = s.ControlNumber,
            Messages = s.Messages,
            ErrorCode = s.ErrorCode,
            SettledAt = s.SettledAt,
            HasPayload = s.Payload != null,
            HasReceipt = s.Receipt != null,
            Provider = c == null ? null : c.Provider,
            Environment = c == null ? null : c.Environment,
        };

    private static IQueryable<T> When<T>(IQueryable<T> query, bool applies, Expression<Func<T, bool>> condition) =>
        applies ? query.Where(condition) : query;
}
