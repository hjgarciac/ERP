using System.Data.Common;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.EntityFrameworkCore;
using Wolverine.Runtime;

namespace Erp.BuildingBlocks.Messaging.Outbox;

internal static class OutboxServiceCollectionExtensions
{
    public static IServiceCollection AddErpOutbox(this IServiceCollection services)
    {
        // Fábricas explícitas: una sola instancia por alcance, también en el código que genera Wolverine.
        services.AddScoped(sp => new IntegrationEventBuffer(sp.GetRequiredService<ILogger<IntegrationEventBuffer>>()));
        services.AddScoped<IIntegrationEventPublisher>(sp => sp.GetRequiredService<IntegrationEventBuffer>());
        services.AddScoped<IModuleSaveInterceptor, OutboxSaveChangesInterceptor>();
        return services;
    }
}

/// <summary>Eventos publicados en el alcance que aún no se guardaron en el outbox.</summary>
internal sealed partial class IntegrationEventBuffer(ILogger<IntegrationEventBuffer> logger) : IIntegrationEventPublisher, IDisposable
{
    private readonly List<IIntegrationEvent> _pending = [];

    public IReadOnlyList<IIntegrationEvent> Pending => _pending;

    public void Publish(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        _pending.Add(integrationEvent);
    }

    public void Clear() => _pending.Clear();

    public void Dispose()
    {
        // Normal si la operación falló; si terminó bien, es un error de programación (faltó SaveChangesAsync).
        if (_pending.Count > 0)
        {
            LogDiscarded(logger, _pending.Count, string.Join(", ", _pending.Select(e => e.GetType().Name).Distinct()));
        }
    }

    [LoggerMessage(EventId = 2501, Level = LogLevel.Warning,
        Message = "Se descartaron {Count} eventos de integración sin un SaveChangesAsync que los guardara: {Events}.")]
    private static partial void LogDiscarded(ILogger logger, int count, string events);
}

/// <summary>
/// Guarda los eventos pendientes en el outbox con la conexión y la transacción del DbContext:
/// <list type="bullet">
/// <item>Sin transacción abierta, abre una que cubre los cambios y los eventos y la confirma al terminar.</item>
/// <item>Con una transacción de quien llama (o del middleware de Wolverine), escribe en ella y espera su commit.</item>
/// </list>
/// Solo después del commit se envían a RabbitMQ. Si el proceso cae antes, o RabbitMQ no está, Erp.Worker los reenvía
/// desde el outbox.
/// </summary>
internal sealed partial class OutboxSaveChangesInterceptor(
    IntegrationEventBuffer buffer,
    ITenantContext tenant,
    IRequestInfo request,
    IServiceProvider services,
    ILogger<OutboxSaveChangesInterceptor> logger)
    : SaveChangesInterceptor, IDbTransactionInterceptor, IModuleSaveInterceptor
{
    private const string Savepoint = "erp_outbox";

    // Sobres ya escritos, a la espera del commit de la transacción que los contiene.
    private readonly List<DbContextOutbox> _awaitingCommit = [];
    private DbContextOutbox? _current;
    private bool _ownsTransaction;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        buffer.Pending.Count == 0
            ? result
            : throw new NotSupportedException("Para publicar eventos de integración use SaveChangesAsync.");

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (buffer.Pending.Count == 0 || eventData.Context is not { } db)
        {
            return result;
        }

        _ownsTransaction = db.Database.CurrentTransaction is null;
        if (_ownsTransaction)
        {
            await db.Database.BeginTransactionAsync(cancellationToken);
        }
        else
        {
            // Si SaveChanges falla, EF Core revierte a su savepoint, posterior a los eventos: hace falta uno propio.
            await db.Database.CurrentTransaction!.CreateSavepointAsync(Savepoint, cancellationToken);
        }

        try
        {
            _current = new DbContextOutbox(services.GetRequiredService<IWolverineRuntime>(), [])
            {
                TenantId = tenant.TenantId?.ToString(),
                CorrelationId = request.CorrelationId,
            };
            _current.Enroll(db);
            foreach (var integrationEvent in buffer.Pending)
            {
                await _current.PublishAsync(integrationEvent);
            }
        }
        catch
        {
            await UndoAsync(db);
            throw;
        }

        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (_current is not { } outbox)
        {
            return result;
        }

        if (_ownsTransaction)
        {
            // El evento de commit (TransactionCommittedAsync) hace el envío.
            _awaitingCommit.Add(outbox);
            await eventData.Context!.Database.CommitTransactionAsync(cancellationToken);
        }
        else
        {
            await eventData.Context!.Database.CurrentTransaction!.ReleaseSavepointAsync(Savepoint, cancellationToken);
            _awaitingCommit.Add(outbox);
        }

        _current = null;
        buffer.Clear();
        return result;
    }

    // Los eventos siguen pendientes en el buffer: si quien llama corrige y repite SaveChangesAsync, se publican entonces.
    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default) =>
        _current is null ? Task.CompletedTask : UndoAsync(eventData.Context!);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default) =>
        _current is null ? Task.CompletedTask : UndoAsync(eventData.Context!);

    public async Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        var committed = _awaitingCommit.ToArray();
        _awaitingCommit.Clear();
        foreach (var outbox in committed)
        {
            try
            {
                await outbox.FlushOutgoingMessagesAsync();
            }
#pragma warning disable CA1031 // El cambio ya está confirmado: un fallo al enviar no puede convertirse en error de la operación.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogDeferred(logger, ex);
            }
        }
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_awaitingCommit.Count > 0)
        {
            // Commit síncrono de quien llama. Enviar solo encola en memoria: no hay E/S que bloquee el hilo.
            TransactionCommittedAsync(transaction, eventData).GetAwaiter().GetResult();
        }
    }

    public Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _awaitingCommit.Clear();
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => _awaitingCommit.Clear();

    private async Task UndoAsync(DbContext db)
    {
        _awaitingCommit.Remove(_current!);
        _current = null;
        if (db.Database.CurrentTransaction is not { } transaction)
        {
            return;
        }

        // CancellationToken.None: si se canceló la operación, aun así hay que deshacer lo escrito.
        if (_ownsTransaction)
        {
            await db.Database.RollbackTransactionAsync(CancellationToken.None);
        }
        else
        {
            await transaction.RollbackToSavepointAsync(Savepoint, CancellationToken.None);
        }
    }

    [LoggerMessage(EventId = 2502, Level = LogLevel.Warning,
        Message = "Los eventos quedaron guardados en el outbox pero no se enviaron todavía; los reenviará Erp.Worker.")]
    private static partial void LogDeferred(ILogger logger, Exception exception);
}
