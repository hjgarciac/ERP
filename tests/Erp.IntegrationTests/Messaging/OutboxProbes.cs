using System.Collections.Concurrent;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Catalog;
using Erp.Modules.Catalog.Infrastructure;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Contracts.Usage;
using Erp.Modules.Platform.Infrastructure;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Erp.IntegrationTests.Messaging;

/// <summary>Evento publicado junto con un cambio de negocio.</summary>
public sealed record OutboxProbe(Guid Id) : IIntegrationEvent;

/// <summary>Evento cuyo handler guarda un producto y falla las primeras <paramref name="Failures"/> veces.</summary>
public sealed record FailingProbe(Guid Id, string Sku, int Failures) : IIntegrationEvent;

/// <summary>Como el handler de uso, pero falla después de contar las primeras <paramref name="Failures"/> veces.</summary>
public sealed record FailingUsageProbe(Guid Id, int Failures) : IIntegrationEvent;

/// <summary>Evento que incumple una regla de negocio: no tiene sentido reintentarlo.</summary>
public sealed record RejectedProbe(Guid Id) : IIntegrationEvent;

public sealed record EventObservation(Guid? TenantId, string CorrelationId, long ProductsVisible);

public sealed class EventLog
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<EventObservation>> _events = new();

    public int Add(Guid id, EventObservation observation)
    {
        var queue = _events.GetOrAdd(id, _ => new ConcurrentQueue<EventObservation>());
        queue.Enqueue(observation);
        return queue.Count;
    }

    public IReadOnlyList<EventObservation> For(Guid id) => _events.TryGetValue(id, out var queue) ? [.. queue] : [];
}

#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class OutboxProbeHandler
{
    public static async Task Handle(
        OutboxProbe probe, CatalogDbContext db, ITenantContext tenant, IRequestInfo request, EventLog log, CancellationToken cancellationToken) =>
        log.Add(probe.Id, new EventObservation(tenant.TenantId, request.CorrelationId, await db.Products.LongCountAsync(cancellationToken)));

    public static async Task Handle(
        FailingProbe probe, CatalogDbContext db, ITenantContext tenant, IRequestInfo request, EventLog log, CancellationToken cancellationToken)
    {
        db.Products.Add(CatalogTestData.NewProduct(probe.Sku));
        await db.SaveChangesAsync(cancellationToken);
        if (log.Add(probe.Id, new EventObservation(tenant.TenantId, request.CorrelationId, 0)) <= probe.Failures)
        {
            throw new TimeoutException("Fallo transitorio de prueba.");
        }
    }

    public static async Task Handle(
        FailingUsageProbe probe, PlatformTenantDbContext db, IUsageRecorder recorder, EventLog log, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        await recorder.RecordAsync(new UsageRecorded(UsageMetrics.FiscalDocuments, 10, DateTimeOffset.UtcNow, DateOnly.FromDateTime(DateTime.UtcNow)), cancellationToken);
        if (log.Add(probe.Id, new EventObservation(null, string.Empty, 0)) <= probe.Failures)
        {
            throw new TimeoutException("Fallo transitorio de prueba.");
        }
    }

    public static void Handle(RejectedProbe probe, EventLog log)
    {
        log.Add(probe.Id, new EventObservation(null, string.Empty, 0));
        throw new DomainException(Error.Conflict("test.rejected", "Rechazado."));
    }
}
#pragma warning restore CA1062
