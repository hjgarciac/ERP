using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Fiscal;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Trabajo de Erp.Worker que avanza de a un paso filas que dicen cuándo les toca. Corre en cuanto hay algo que hacer y en cada pasada
/// periódica; varios workers se reparten las filas.
/// </summary>
internal abstract partial class FiscalWork(TenantScopeFactory tenants, ILogger logger)
{
    /// <summary>Por tenant y pasada: uno con muchos pendientes no deja esperando a los demás.</summary>
    internal const int BatchSize = 50;

    private const int Tries = 3;

    protected TenantScopeFactory Tenants => tenants;

    /// <summary>Una pasada por los tenants con trabajo.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenantId in await ListPendingAsync(cancellationToken))
        {
            try
            {
                await RunAsync(tenantId, cancellationToken);
            }
#pragma warning disable CA1031 // Un tenant que falla no detiene a los demás; se reintenta en la siguiente pasada.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogTenantFailed(logger, ex, GetType().Name, tenantId);
            }
        }
    }

    /// <summary>Da un paso a las filas del tenant que ya les toca.</summary>
    public async Task RunAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var due = await tenants.ExecuteAsync(
            tenantId,
            async (services, ct) =>
            {
                var store = services.GetRequiredService<IFiscalStore>();
                await MeasureAsync(store, tenantId, ct);
                return await ListDueAsync(store, services.GetRequiredService<TimeProvider>().GetUtcNow(), BatchSize, ct);
            },
            cancellationToken);
        foreach (var id in due)
        {
            try
            {
                await AdvanceAsync(tenantId, id, cancellationToken);
            }
#pragma warning disable CA1031 // Un documento que falla no detiene a los demás; queda tomado hasta que venza su plazo.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                LogItemFailed(logger, ex, GetType().Name, id, tenantId);
            }
        }
    }

    /// <summary>Un paso de una fila. No hace nada si no le toca o la tiene otro worker.</summary>
    public abstract Task AdvanceAsync(Guid tenantId, Guid id, CancellationToken cancellationToken);

    protected abstract Task<IReadOnlyList<Guid>> ListPendingAsync(CancellationToken cancellationToken);

    /// <summary>Publica cuánto trabajo espera el tenant, antes de empezar a hacerlo.</summary>
    protected virtual Task MeasureAsync(IFiscalStore store, Guid tenantId, CancellationToken cancellationToken) => Task.CompletedTask;

    protected abstract Task<List<Guid>> ListDueAsync(IFiscalStore store, DateTimeOffset now, int limit, CancellationToken cancellationToken);

    protected Task<Result> MoveAsync(Guid tenantId, PendingTransition pending, CancellationToken cancellationToken) =>
        RepeatAsync(
            tenantId,
            pending.DocumentId,
            (services, ct) => services.GetRequiredService<IssuedDocuments>()
                .MoveAsync(pending.Store, pending.DocumentId, pending.Transition, pending.Reason, ct),
            cancellationToken);

    /// <summary>
    /// Un cambio sobre un documento, en un alcance nuevo cada vez: el PDF, la transmisión y la entrega lo tocan casi a la vez, y quien
    /// llega segundo debe volver a leerlo.
    /// </summary>
    protected async Task<T> RepeatAsync<T>(
        Guid tenantId, Guid documentId, Func<IServiceProvider, CancellationToken, Task<T>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await tenants.ExecuteAsync(tenantId, change, cancellationToken);
            }
#pragma warning disable CA1031 // Se repite; si persiste, sube y la siguiente pasada lo retoma.
            catch (Exception ex) when (attempt < Tries && ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogRepeated(logger, ex, documentId);
            }
        }
    }

    [LoggerMessage(EventId = 5801, Level = LogLevel.Error, Message = "Falló {Work} en el tenant {TenantId}.")]
    private static partial void LogTenantFailed(ILogger logger, Exception exception, string work, Guid tenantId);

    [LoggerMessage(EventId = 5802, Level = LogLevel.Error, Message = "Falló {Work} con {ItemId} del tenant {TenantId}.")]
    private static partial void LogItemFailed(ILogger logger, Exception exception, string work, Guid itemId, Guid tenantId);

    [LoggerMessage(EventId = 5803, Level = LogLevel.Warning, Message = "Se repite el cambio del documento {DocumentId}.")]
    private static partial void LogRepeated(ILogger logger, Exception exception, Guid documentId);
}
