using System.Data.Common;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Calculation;
using Erp.Documents.Fiscal;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Erp.Documents.Issuing;

/// <summary>
/// Motor de documentos sobre el DbContext del módulo que los guarda (<typeparamref name="TContext"/>, que mapea el modelo con
/// <c>ApplyDocumentModel</c>). No comprueba permisos: ya lo hizo quien llama.
/// <para>
/// La emisión es atómica: valida, calcula (con las reglas vigentes), fija la tasa y prepara los efectos ANTES de la
/// transacción, porque leen otros módulos; dentro de ella guarda el cálculo, comprueba los pendientes de los vínculos, aplica
/// los efectos, toma el consecutivo (lo último, para bloquear la serie lo menos posible), marca el documento emitido y deja
/// el evento en el outbox. Si algo falla se revierte todo, también el consecutivo y las existencias.
/// </para>
/// </summary>
public sealed class DocumentEngine<TContext>(
    TContext db,
    DocumentTypeRegistry types,
    ILocalizationExtensions localization,
    DocumentCalculator calculator,
    IDocumentNumbering numbering,
    IDocumentCurrencies currencies,
    IBranchCalendar calendar,
    IEnumerable<IDocumentEffect> effects,
    IEnumerable<IDocumentTransitionGuard> guards,
    IEnumerable<IDocumentTransitionEffect> transitionEffects,
    IIntegrationEventPublisher events,
    ICurrentUser user,
    TimeProvider clock)
    : IDocumentStore
    where TContext : ModuleDbContext
{
    private const int AttachTries = 5;

    /// <summary>Esquema donde viven los documentos de este motor; viaja en los eventos.</summary>
    public string Store => db.Schema;

    public Result<Document> CreateDraft(string documentType, DocumentHeader header)
    {
        var type = types.Find(documentType);
        if (type.IsFailure)
        {
            return Result.Failure<Document>(type.Error);
        }

        var document = Document.CreateDraft(type.Value, header);
        if (document.IsSuccess)
        {
            db.Add(document.Value);
        }

        return document;
    }

    /// <summary>El documento con sus líneas e impuestos, para leerlo o editarlo; <c>null</c> si no existe.</summary>
    public Task<Document?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            ct => db.Set<Document>()
                .Include(d => d.Lines.OrderBy(l => l.LineNumber)).ThenInclude(l => l.Taxes)
                .Include(d => d.Taxes)
                .AsSplitQuery()
                .FirstOrDefaultAsync(d => d.Id == id, ct),
            cancellationToken);

    /// <summary>El documento sin sus líneas ni sus impuestos, para quien solo necesita la cabecera.</summary>
    public Task<Document?> FindHeaderAsync(Guid id, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(ct => db.Set<Document>().FirstOrDefaultAsync(d => d.Id == id, ct), cancellationToken);

    /// <summary>Versión de la fila para la concurrencia optimista (la devuelve el cliente al editar o emitir).</summary>
    public uint VersionOf(Document document) => db.GetVersion(document);

    public Task<int> SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    /// <summary>Elimina un borrador (un emitido no se elimina: se anula o se corrige con otro documento).</summary>
    public async Task<Result> DeleteDraftAsync(Document document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.IsEditable)
        {
            return Result.Failure(DocumentErrors.NotEditable.With("status", document.Status));
        }

        var links = await db.ReadInTenantAsync(
            ct => db.Set<DocumentLink>().Where(l => l.DocumentId == document.Id).ToListAsync(ct), cancellationToken);
        db.RemoveRange(links);
        db.Remove(document);
        return Result.Success();
    }

    /// <summary>Vincula una línea del borrador con la de un documento emitido; la cantidad se valida contra el pendiente al emitir.</summary>
    public Result<DocumentLink> Link(Document target, Guid lineId, Document source, Guid sourceLineId, string kind, decimal quantityBase)
    {
        var link = DocumentLink.Create(target, lineId, source, sourceLineId, kind, quantityBase);
        if (link.IsSuccess)
        {
            db.Add(link.Value);
        }

        return link;
    }

    /// <summary>Lo que queda de cada línea del documento de origen para esa clase de vínculo (facturar, recibir, devolver...).</summary>
    public Task<IReadOnlyList<LinePending>> GetPendingAsync(Guid sourceDocumentId, string kind, CancellationToken cancellationToken) =>
        db.ReadInTenantAsync(
            async ct =>
            {
                var lines = await db.Set<DocumentLine>()
                    .Where(l => l.DocumentId == sourceDocumentId && l.Kind == DocumentLineKind.Item)
                    .OrderBy(l => l.LineNumber)
                    .Select(l => new { l.Id, l.LineNumber, l.QuantityBase })
                    .ToListAsync(ct);
                var linked = await LinkedAsync([.. lines.Select(l => l.Id)], kind, excludeDocumentId: null, ct);
                return (IReadOnlyList<LinePending>)
                    [.. lines.Select(l => new LinePending(l.Id, l.LineNumber, l.QuantityBase, linked.GetValueOrDefault(l.Id)))];
            },
            cancellationToken);

    /// <summary>Calcula un borrador con las reglas vigentes y le pone los importes. Hay que guardar después.</summary>
    public async Task<Result<DocumentCalculationResult>> RecalculateAsync(Document document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!document.IsEditable)
        {
            return Result.Failure<DocumentCalculationResult>(DocumentErrors.NotEditable.With("status", document.Status));
        }

        var type = await TypeOfAsync(document, cancellationToken);
        if (type.IsFailure)
        {
            return Result.Failure<DocumentCalculationResult>(type.Error);
        }

        var now = await calendar.NowAsync(document.BranchId, cancellationToken);
        if (now is null)
        {
            return Result.Failure<DocumentCalculationResult>(DocumentErrors.BranchNotFound);
        }

        var calculated = await CalculateAsync(document, type.Value, document.DocumentDate ?? now.Date, cancellationToken);
        if (calculated.IsFailure)
        {
            return calculated;
        }

        var applied = document.ApplyCalculation(calculated.Value);
        return applied.IsSuccess ? calculated : Result.Failure<DocumentCalculationResult>(applied.Error);
    }

    /// <summary>
    /// Vuelve a calcular un documento sin tocarlo. Un emitido se calcula con la versión de reglas que guardó, así que el
    /// resultado debe coincidir con sus importes: sirve para auditar o para prorratear una nota con las mismas reglas.
    /// </summary>
    public async Task<Result<DocumentCalculationResult>> CalculateAsync(Document document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        var type = await TypeOfAsync(document, cancellationToken);
        if (type.IsFailure)
        {
            return Result.Failure<DocumentCalculationResult>(type.Error);
        }

        var date = document.DocumentDate ?? (await calendar.NowAsync(document.BranchId, cancellationToken))?.Date;
        return date is { } on
            ? await CalculateAsync(document, type.Value, on, cancellationToken)
            : Result.Failure<DocumentCalculationResult>(DocumentErrors.BranchNotFound);
    }

    /// <summary>Emite el borrador de forma atómica (ver la descripción del tipo).</summary>
    /// <param name="id">Documento.</param>
    /// <param name="expectedVersion">Versión que vio el cliente; si otro lo cambió, falla por concurrencia.</param>
    /// <param name="cancellationToken">Cancelación.</param>
    public async Task<Result<Document>> IssueAsync(Guid id, uint? expectedVersion, CancellationToken cancellationToken)
    {
        using var activity = ErpTelemetry.Source.StartActivity(DocumentMetrics.ActivityName);
        var started = clock.GetTimestamp();
        var document = await FindAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure<Document>(DocumentErrors.NotFound);
        }

        activity?.SetTag("document_type", document.DocumentType);
        var outcome = DocumentMetrics.Failed;
        try
        {
            var issued = await IssueAsync(document, expectedVersion, cancellationToken);
            outcome = issued.IsSuccess ? DocumentMetrics.Issued : DocumentMetrics.Refused;
            return issued;
        }
        finally
        {
            DocumentMetrics.Record(document.TenantId, document.DocumentType, outcome, clock.GetElapsedTime(started));
        }
    }

    private async Task<Result<Document>> IssueAsync(Document document, uint? expectedVersion, CancellationToken cancellationToken)
    {
        if (expectedVersion is { } version)
        {
            db.ExpectVersion(document, version);
        }

        var type = await TypeOfAsync(document, cancellationToken);
        if (type.IsFailure)
        {
            return Result.Failure<Document>(type.Error);
        }

        var prepared = await PrepareIssueAsync(document, type.Value, cancellationToken);
        if (prepared.IsFailure)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<Document>(prepared.Error);
        }

        var issued = await InTransactionAsync(
            (transaction, ct) => IssueInTransactionAsync(document, type.Value, prepared.Value, transaction, ct), cancellationToken);
        return issued.IsSuccess ? Result.Success(document) : Result.Failure<Document>(issued.Error);
    }

    /// <summary>Aplica una transición (anular, estados fiscales...) a un documento ya emitido.</summary>
    public async Task<Result<Document>> TransitionAsync(
        Guid id, DocumentTrack track, string transition, string? reason, uint? expectedVersion, CancellationToken cancellationToken)
    {
        var document = await FindAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure<Document>(DocumentErrors.NotFound);
        }

        if (expectedVersion is { } version)
        {
            db.ExpectVersion(document, version);
        }

        var type = await TypeOfAsync(document, cancellationToken);
        if (type.IsFailure)
        {
            return Result.Failure<Document>(type.Error);
        }

        if (track == DocumentTrack.Lifecycle && transition == DocumentStates.Issue)
        {
            return await IssueAsync(id, expectedVersion, cancellationToken);
        }

        return await MoveAsync(document, type.Value, track, transition, reason, cancellationToken);
    }

    private async Task<Result<Document>> MoveAsync(
        Document document, DocumentTypeDefinition type, DocumentTrack track, string transition, string? reason, CancellationToken cancellationToken)
    {
        // Un borrador solo se emite o se elimina; las demás acciones son de documentos emitidos.
        var found = document.IsEditable ? null : type.Track(track).Find(transition, document.StatusOf(track));
        if (found is null)
        {
            return Result.Failure<Document>(NotAllowed(transition, document.StatusOf(track)));
        }

        var reasonText = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if ((found.RequiresReason && reasonText is null) || reasonText is { Length: > Document.ReasonMaxLength })
        {
            return Result.Failure<Document>(DocumentErrors.ReasonRequired.With("transition", transition));
        }

        var checkedGuards = await CheckGuardsAsync(new DocumentTransitionRequest(document, type, track, found, reasonText), cancellationToken);
        if (checkedGuards.IsFailure)
        {
            return Result.Failure<Document>(checkedGuards.Error);
        }

        if (track == DocumentTrack.Lifecycle && type.Lifecycle.FindState(found.To)!.IsVoided &&
            await RequiresCreditNoteAsync(document, cancellationToken))
        {
            return Result.Failure<Document>(LocalizationErrors.CreditNoteRequired.With("fiscalStatus", document.FiscalStatus));
        }

        var prepared = new List<IPreparedEffect>();
        foreach (var effect in transitionEffects.Where(e => e.AppliesTo(document, type, track, found)))
        {
            var ready = await effect.PrepareAsync(document, found, cancellationToken);
            if (ready.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<Document>(ready.Error);
            }

            prepared.Add(ready.Value);
        }

        var from = document.StatusOf(track);
        var moved = await InTransactionAsync(
            async (transaction, ct) =>
            {
                foreach (var effect in prepared)
                {
                    var applied = await effect.ApplyAsync(document, transaction, ct);
                    if (applied.IsFailure)
                    {
                        return applied;
                    }
                }

                document.Move(track, type.Track(track).FindState(found.To)!, reasonText, clock.GetUtcNow());
                events.Publish(new DocumentStatusChanged(
                    document.Id, Store, document.DocumentType, TrackName(track), found.Code, from, found.To, reasonText));
                await db.SaveChangesAsync(ct);
                return Result.Success();
            },
            cancellationToken);
        return moved.IsSuccess ? Result.Success(document) : Result.Failure<Document>(moved.Error);
    }

    async Task<IReadOnlyList<Document>> IDocumentStore.ListIssuedAsync(
        Guid companyId, IReadOnlyCollection<string>? documentTypes, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        await db.ReadInTenantAsync(
            ct =>
            {
                var issued = db.Set<Document>().AsNoTracking().AsSplitQuery()
                    .Include(d => d.Lines).ThenInclude(l => l.Taxes).Include(d => d.Taxes)
                    .Where(d => d.CompanyId == companyId && d.IssuedAt != null && d.DocumentDate >= from && d.DocumentDate <= to);
                if (documentTypes is not null)
                {
                    issued = issued.Where(d => documentTypes.Contains(d.DocumentType));
                }

                return issued.OrderBy(d => d.DocumentDate).ThenBy(d => d.Id).ToListAsync(ct);
            },
            cancellationToken);

    async Task<Result> IDocumentStore.AttachPdfAsync(Guid id, string objectKey, bool replace, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var document = await FindHeaderAsync(id, cancellationToken);
            if (document is null)
            {
                return Result.Failure(DocumentErrors.NotFound);
            }

            if (document.PdfObjectKey is not null && !replace)
            {
                return Result.Success();
            }

            document.AttachPdf(objectKey, clock.GetUtcNow());
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Result.Success();
            }
            catch (DbUpdateConcurrencyException) when (attempt < AttachTries)
            {
                // El documento se leyó antes de generar el PDF, y en ese rato es normal que cambie su estado fiscal: se vuelve a leer y se
                // anota. Dejarlo fallar repetiría el mensaje entero, con otra conversión a PDF.
                db.ChangeTracker.Clear();
            }
        }
    }

    Task<Result> IDocumentStore.MoveFiscalAsync(Guid id, string transition, string? reason, CancellationToken cancellationToken) =>
        MoveFiscalAsync(id, _ => transition, reason, cancellationToken);

    Task<Result> IDocumentStore.ReopenFiscalAsync(Guid id, CancellationToken cancellationToken) =>
        MoveFiscalAsync(id, type => type.FiscalTransitionOnIssue, null, cancellationToken);

    /// <summary>
    /// Se lee solo la cabecera: el worker mueve cada documento varias veces después de emitirlo, y ninguna condición ni efecto de la
    /// pista fiscal mira sus líneas.
    /// </summary>
    private async Task<Result> MoveFiscalAsync(
        Guid id, Func<DocumentTypeDefinition, string?> choose, string? reason, CancellationToken cancellationToken)
    {
        var document = await FindHeaderAsync(id, cancellationToken);
        if (document is null)
        {
            return Result.Failure(DocumentErrors.NotFound);
        }

        var type = await TypeOfAsync(document, cancellationToken);
        if (type.IsFailure)
        {
            return Result.Failure(type.Error);
        }

        if (choose(type.Value) is not { } transition)
        {
            return Result.Failure(NotAllowed("resend", document.FiscalStatus));
        }

        // Ya se aplicó: quien la pide pudo caerse antes de anotarlo.
        if (type.Value.Fiscal.Find(transition, document.FiscalStatus) is null && type.Value.Fiscal.LeadsTo(transition, document.FiscalStatus))
        {
            return Result.Success();
        }

        var moved = await MoveAsync(document, type.Value, DocumentTrack.Fiscal, transition, reason, cancellationToken);
        return moved.IsSuccess ? Result.Success() : Result.Failure(moved.Error);
    }

    /// <summary>El tipo como lo ve la empresa del documento: con los estados fiscales de su paquete.</summary>
    private async Task<Result<DocumentTypeDefinition>> TypeOfAsync(Document document, CancellationToken cancellationToken) =>
        types.Find(document.DocumentType, (await localization.FindCompanyAsync(document.CompanyId, cancellationToken))?.Package?.Code);

    /// <summary>
    /// Última defensa para cualquier tipo de documento: el módulo dueño pudo haberlo comprobado ya con un mensaje más preciso.
    /// Lo que nunca salió de la empresa no necesita preguntarse.
    /// </summary>
    private async Task<bool> RequiresCreditNoteAsync(Document document, CancellationToken cancellationToken)
    {
        if (document.FiscalStatus == DocumentStates.FiscalNone)
        {
            return false;
        }

        var package = (await localization.FindCompanyAsync(document.CompanyId, cancellationToken))?.Package;
        var decision = await localization.Get<IAnnulmentPolicy>(package).DecideAsync(document.ToAnnulmentRequest(package), cancellationToken);
        return decision == AnnulmentDecision.CreditNote;
    }

    private async Task<Result<IssuePlan>> PrepareIssueAsync(Document document, DocumentTypeDefinition type, CancellationToken cancellationToken)
    {
        var transition = type.Lifecycle.Find(DocumentStates.Issue, document.Status);
        if (transition is null || !document.IsEditable)
        {
            return Result.Failure<IssuePlan>(document.IsEditable
                ? NotAllowed(DocumentStates.Issue, document.Status)
                : DocumentErrors.NotEditable.With("status", document.Status));
        }

        if (document.Lines.All(l => l.Kind != DocumentLineKind.Item))
        {
            return Result.Failure<IssuePlan>(DocumentErrors.NoLines);
        }

        if (type.RequiresParty && document.PartyId is null)
        {
            return Result.Failure<IssuePlan>(DocumentErrors.PartyRequired);
        }

        var guarded = await CheckGuardsAsync(
            new DocumentTransitionRequest(document, type, DocumentTrack.Lifecycle, transition, null), cancellationToken);
        if (guarded.IsFailure)
        {
            return Result.Failure<IssuePlan>(guarded.Error);
        }

        var now = await calendar.NowAsync(document.BranchId, cancellationToken);
        if (now is null)
        {
            return Result.Failure<IssuePlan>(DocumentErrors.BranchNotFound);
        }

        NumberingChoice? choice = null;
        if (type.IsNumbered)
        {
            var selected = await numbering.SelectAsync(type.Code, document.BranchId, document.PointOfSale, cancellationToken);
            if (selected.IsFailure)
            {
                return Result.Failure<IssuePlan>(selected.Error);
            }

            choice = selected.Value;
        }

        var date = document.DocumentDate ?? now.Date;
        var rates = await FixRatesAsync(document, type, date, now.Time, cancellationToken);
        if (rates.IsFailure)
        {
            return Result.Failure<IssuePlan>(rates.Error);
        }

        // La emisión recalcula con las reglas vigentes en su fecha (no con las del borrador), o con las de su origen si el tipo
        // lo pide, y guarda la versión usada.
        var calculated = await CalculateAsync(document, type, date, cancellationToken);
        if (calculated.IsFailure)
        {
            return Result.Failure<IssuePlan>(calculated.Error);
        }

        var applied = document.ApplyCalculation(calculated.Value);
        if (applied.IsFailure)
        {
            return Result.Failure<IssuePlan>(applied.Error);
        }

        var preparedEffects = new List<IPreparedEffect>();
        foreach (var effect in effects.Where(e => e.AppliesTo(document, type)))
        {
            var prepared = await effect.PrepareAsync(document, cancellationToken);
            if (prepared.IsFailure)
            {
                return Result.Failure<IssuePlan>(prepared.Error);
            }

            preparedEffects.Add(prepared.Value);
        }

        return Result.Success(new IssuePlan(transition, choice, date, preparedEffects));
    }

    private async Task<Result> IssueInTransactionAsync(
        Document document, DocumentTypeDefinition type, IssuePlan plan, DbTransaction transaction, CancellationToken cancellationToken)
    {
        // Primero el cálculo, aún como borrador: la base de datos no deja tocar líneas ni importes de un emitido.
        await db.SaveChangesAsync(cancellationToken);

        var links = await CheckLinksAsync(document, cancellationToken);
        if (links.IsFailure)
        {
            return links;
        }

        foreach (var effect in plan.Effects)
        {
            var applied = await effect.ApplyAsync(document, transaction, cancellationToken);
            if (applied.IsFailure)
            {
                return applied;
            }
        }

        AssignedNumber? number = null;
        if (plan.Numbering is { } choice)
        {
            var next = await numbering.NextAsync(choice, transaction, cancellationToken);
            if (next.IsFailure)
            {
                return next;
            }

            number = next.Value;
        }

        var now = clock.GetUtcNow();
        document.MarkIssued(number, plan.Date, plan.Transition.To, user.UserId, now);
        if (type.FiscalTransitionOnIssue is { } fiscal &&
            type.Fiscal.Find(fiscal, document.FiscalStatus) is { } fiscalTransition)
        {
            document.Move(DocumentTrack.Fiscal, type.Fiscal.FindState(fiscalTransition.To)!, null, now);
        }

        foreach (var effect in plan.Effects.OfType<INumberedEffect>())
        {
            var applied = await effect.ApplyNumberedAsync(document, transaction, cancellationToken);
            if (applied.IsFailure)
            {
                return applied;
            }
        }

        events.Publish(new DocumentIssued(
            document.Id,
            Store,
            document.DocumentType,
            document.NumberText,
            document.CompanyId,
            document.BranchId,
            document.PartyId,
            document.DocumentDate!.Value,
            document.CurrencyCode,
            document.Total,
            document.FiscalStatus));
        if (document.FiscalStatus != DocumentStates.FiscalNone)
        {
            events.Publish(new FiscalDocumentIssued(document.Id, Store));
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// Con los documentos de origen bloqueados, ningún otro destino puede tomar el mismo pendiente a la vez: lo que se
    /// compruebe aquí sigue siendo cierto al confirmar.
    /// </summary>
    private async Task<Result> CheckLinksAsync(Document document, CancellationToken cancellationToken)
    {
        var own = await db.Set<DocumentLink>().Where(l => l.DocumentId == document.Id).ToListAsync(cancellationToken);
        if (own.Count == 0)
        {
            return Result.Success();
        }

        var sources = own.Select(l => l.SourceDocumentId).Distinct().Order().ToArray();
        // El esquema es una constante del DbContext del módulo, no un dato de usuario; los valores van parametrizados.
        var lockSql = "SELECT 1 FROM \"" + db.Schema + "\".\"document\" WHERE tenant_id = {0} AND id = ANY({1}) ORDER BY id FOR UPDATE";
        await db.Database.ExecuteSqlRawAsync(lockSql, [document.TenantId, sources], cancellationToken);

        var sourceLines = await db.Set<DocumentLine>()
            .Where(l => sources.Contains(l.DocumentId))
            .Join(
                db.Set<Document>().Where(d => d.IssuedAt != null && d.VoidedAt == null),
                l => l.DocumentId,
                d => d.Id,
                (l, d) => new { l.Id, l.LineNumber, l.QuantityBase })
            .ToDictionaryAsync(l => l.Id, cancellationToken);
        foreach (var kind in own.GroupBy(l => l.Kind))
        {
            var lineIds = kind.Select(l => l.SourceLineId).Distinct().ToArray();
            var linked = await LinkedAsync(lineIds, kind.Key, document.Id, cancellationToken);
            foreach (var requested in kind.GroupBy(l => l.SourceLineId))
            {
                if (!sourceLines.TryGetValue(requested.Key, out var line))
                {
                    return Result.Failure(DocumentErrors.LinkSourceInvalid);
                }

                var pending = line.QuantityBase - linked.GetValueOrDefault(requested.Key);
                var quantity = requested.Sum(l => l.QuantityBase);
                if (quantity > pending)
                {
                    return Result.Failure(DocumentErrors.LinkExceedsPending
                        .With("line", line.LineNumber).With("pending", pending).With("requested", quantity));
                }
            }
        }

        return Result.Success();
    }

    private async Task<Dictionary<Guid, decimal>> LinkedAsync(
        Guid[] sourceLineIds, string kind, Guid? excludeDocumentId, CancellationToken cancellationToken) =>
        await db.Set<DocumentLink>()
            .Where(l => sourceLineIds.Contains(l.SourceLineId) && l.Kind == kind && l.DocumentId != excludeDocumentId)
            .Join(
                db.Set<Document>().Where(d => d.IssuedAt != null && d.VoidedAt == null),
                l => l.DocumentId,
                d => d.Id,
                (l, d) => l)
            .GroupBy(l => l.SourceLineId)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.QuantityBase) })
            .ToDictionaryAsync(g => g.Key, g => g.Quantity, cancellationToken);

    private async Task<Result> FixRatesAsync(
        Document document, DocumentTypeDefinition type, DateOnly date, TimeOnly time, CancellationToken cancellationToken)
    {
        if (!document.IsRateFixed)
        {
            var rate = document.CurrencyCode == document.BaseCurrencyCode
                ? Result.Success(FixedRate.Same(type.RateType))
                : await currencies.GetRateAsync(document.CurrencyCode, document.BaseCurrencyCode, date, time, type.RateType, cancellationToken);
            var fixedRate = rate.IsSuccess ? document.FixRate(rate.Value) : rate;
            if (fixedRate.IsFailure)
            {
                return fixedRate;
            }
        }

        if (document.ReferenceCurrencyCode is { } reference && document.ReferenceRate is null)
        {
            var rate = reference == document.CurrencyCode
                ? Result.Success(FixedRate.Same(type.RateType))
                : await currencies.GetRateAsync(reference, document.CurrencyCode, date, time, type.RateType, cancellationToken);
            var fixedRate = rate.IsSuccess ? document.FixReferenceRate(rate.Value) : rate;
            if (fixedRate.IsFailure)
            {
                return fixedRate;
            }
        }

        return Result.Success();
    }

    private async Task<Result<DocumentCalculationResult>> CalculateAsync(
        Document document, DocumentTypeDefinition type, DateOnly date, CancellationToken cancellationToken)
    {
        var pin = await TaxRulesPinAsync(document, type, cancellationToken);
        if (pin.IsFailure)
        {
            return Result.Failure<DocumentCalculationResult>(pin.Error);
        }

        var currency = await currencies.FindAsync(document.CurrencyCode, cancellationToken);
        var baseCurrency = await currencies.FindAsync(document.BaseCurrencyCode, cancellationToken);
        var reference = document.ReferenceCurrencyCode is { } code ? await currencies.FindAsync(code, cancellationToken) : null;
        if (currency is null || baseCurrency is null || (document.ReferenceCurrencyCode is not null && reference is null))
        {
            return Result.Failure<DocumentCalculationResult>(DocumentErrors.CurrencyUnknown);
        }

        var scope = document.IsEditable ? type.RoundingScope : document.RoundingScope;
        var options = new CalculationOptions(
            pin.Value.Date ?? date,
            RoundingPolicy.For(currency.Currency, scope, type.HasFixedAmounts ? 0m : currency.CashIncrement),
            RoundingPolicy.For(baseCurrency.Currency, scope),
            reference is null ? null : RoundingPolicy.For(reference.Currency, scope),
            pin.Value.RuleSetId)
        {
            WithoutTaxRules = pin.Value.WithoutRules || type.HasFixedAmounts,
            TaxSources = pin.Value.Sources,
            PinnedTaxUnitValues = pin.Value.UnitValues,
        };
        return await calculator.CalculateAsync(document, type, options, cancellationToken);
    }

    /// <summary>
    /// Qué versión de las reglas de impuestos usa el cálculo. Un emitido, la que guardó (o ninguna, si se calculó sin reglas
    /// publicadas): recalcularlo da lo mismo aunque después se publiquen otras. Un borrador, la vigente; salvo que su tipo la
    /// tome de sus orígenes (<see cref="DocumentTypeDefinition.TaxRulesFromLinkKind"/>), que deben tener todos la misma. En ese
    /// caso también valen la fecha y las bases de los orígenes: una tarifa que cambió después de la factura no cambia su nota.
    /// </summary>
    private async Task<Result<TaxRulesPin>> TaxRulesPinAsync(Document document, DocumentTypeDefinition type, CancellationToken cancellationToken)
    {
        var own = document.IsEditable ? new TaxRulesPin(null, false) : new TaxRulesPin(document.TaxRuleSetId, document.TaxRuleSetId is null)
        {
            UnitValues = document.TaxUnitValues ?? [],
        };
        if (type.TaxRulesFromLinkKind is not { } kind)
        {
            return Result.Success(own);
        }

        // Los vínculos de un borrador que aún no se guarda están solo en memoria.
        var pending = db.ChangeTracker.Entries<DocumentLink>()
            .Where(e => e.State == EntityState.Added && e.Entity.DocumentId == document.Id && e.Entity.Kind == kind)
            .Select(e => e.Entity.SourceDocumentId)
            .ToList();
        var origins = await db.ReadInTenantAsync(
            async ct =>
            {
                var stored = await db.Set<DocumentLink>().AsNoTracking()
                    .Where(l => l.DocumentId == document.Id && l.Kind == kind)
                    .Select(l => l.SourceDocumentId)
                    .ToListAsync(ct);
                var sources = stored.Concat(pending).Distinct().ToArray();
                return await db.Set<Document>().AsNoTracking().Include(d => d.Lines)
                    .Where(d => sources.Contains(d.Id))
                    .OrderBy(d => d.Id)
                    .ToListAsync(ct);
            },
            cancellationToken);
        if (origins.Count == 0)
        {
            return Result.Success(own);
        }

        if (origins.Any(d => d.TaxRuleSetId != origins[0].TaxRuleSetId))
        {
            return Result.Failure<TaxRulesPin>(DocumentErrors.TaxRulesMismatch);
        }

        // Lo mismo con las unidades ligadas a una tasa: facturas de días distintos se corrigen por separado si sus reglas las usan.
        var unitValues = origins.SelectMany(d => d.TaxUnitValues ?? []).DistinctBy(v => (v.Unit, v.Value)).ToList();
        if (unitValues.DistinctBy(v => v.Unit).Count() != unitValues.Count)
        {
            return Result.Failure<TaxRulesPin>(DocumentErrors.TaxRulesMismatch);
        }

        var taxSources = new List<TaxSource>(origins.Count);
        foreach (var origin in origins)
        {
            var originType = types.Find(origin.DocumentType);
            if (originType.IsFailure)
            {
                return Result.Failure<TaxRulesPin>(originType.Error);
            }

            taxSources.Add(new TaxSource(origin, originType.Value));
        }

        return Result.Success(new TaxRulesPin(origins[0].TaxRuleSetId, origins[0].TaxRuleSetId is null)
        {
            Date = origins.Max(d => d.DocumentDate),
            Sources = taxSources,
            UnitValues = unitValues,
        });
    }

    private async Task<Result> CheckGuardsAsync(DocumentTransitionRequest request, CancellationToken cancellationToken)
    {
        foreach (var guard in request.Transition.Guards)
        {
            var passed = guard(request.Document);
            if (passed.IsFailure)
            {
                return passed;
            }
        }

        foreach (var guard in guards)
        {
            var passed = await guard.CheckAsync(request, cancellationToken);
            if (passed.IsFailure)
            {
                return passed;
            }
        }

        return Result.Success();
    }

    private async Task<Result> InTransactionAsync(Func<DbTransaction, CancellationToken, Task<Result>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        Result result;
        try
        {
            result = await work(transaction.GetDbTransaction(), cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }

        if (result.IsFailure)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            return result;
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static Error NotAllowed(string transition, string status) =>
        DocumentErrors.TransitionNotAllowed.With("transition", transition).With("status", status);

    private static string TrackName(DocumentTrack track) => track == DocumentTrack.Fiscal ? "fiscal" : "lifecycle";

    /// <param name="RuleSetId">Versión fijada; <c>null</c> = la vigente, salvo que <paramref name="WithoutRules"/>.</param>
    /// <param name="WithoutRules">La versión fijada es «ninguna»: sin impuestos.</param>
    private sealed record TaxRulesPin(Guid? RuleSetId, bool WithoutRules)
    {
        /// <summary>Fecha con que se eligen las reglas y los atributos; <c>null</c> = la del documento.</summary>
        public DateOnly? Date { get; init; }

        public IReadOnlyList<TaxSource> Sources { get; init; } = [];

        /// <summary>Valores de las unidades ligadas a una tasa que ya quedaron fijados.</summary>
        public IReadOnlyList<TaxUnitValue> UnitValues { get; init; } = [];
    }

    private sealed record IssuePlan(DocumentTransition Transition, NumberingChoice? Numbering, DateOnly Date, IReadOnlyList<IPreparedEffect> Effects);
}
