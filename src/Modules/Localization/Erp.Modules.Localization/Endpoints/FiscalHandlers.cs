using Erp.BuildingBlocks.Tenancy;
using Erp.Documents.Issuing;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>
/// Handler del worker: transmite el documento en cuanto se emite. Lo que falle después de ponerlo en la fila lo retoma el trabajo
/// periódico, así que un proveedor caído no llena la cola de errores.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
public static class FiscalDocumentHandler
{
    public static async Task Handle(
        FiscalDocumentIssued message, ITenantContext tenant, TenantScopeFactory scopes, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant.");
        var (submission, transmitter) = await scopes.ExecuteAsync(
            tenantId,
            async (services, ct) => (
                await services.GetRequiredService<FiscalSubmissions>().EnqueueAsync(message.Store, message.DocumentId, ct),
                services.GetRequiredService<FiscalTransmitter>()),
            cancellationToken);
        if (submission is { } id)
        {
            await transmitter.AdvanceAsync(tenantId, id, cancellationToken);
        }
    }
}

/// <summary>Handler del worker: entrega un documento aceptado. Lo que falle lo retoma el trabajo periódico.</summary>
public static class FiscalDeliveryHandler
{
    public static async Task Handle(
        FiscalDeliveryRequested message, ITenantContext tenant, TenantScopeFactory scopes, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant.");
        var deliverer = await scopes.ExecuteAsync(
            tenantId, (services, _) => Task.FromResult(services.GetRequiredService<FiscalDeliverer>()), cancellationToken);
        await deliverer.AdvanceAsync(tenantId, message.DeliveryId, cancellationToken);
    }
}

/// <summary>Handler del worker: prueba una conexión con su proveedor y guarda el resultado.</summary>
public static class FiscalConnectionTestHandler
{
    public static Task Handle(
        FiscalConnectionTestRequested message, ITenantContext tenant, TenantScopeFactory scopes, CancellationToken cancellationToken) =>
        scopes.ExecuteAsync(
            tenant.TenantId ?? throw new InvalidOperationException("El middleware de mensajes exige un tenant."),
            (services, ct) => services.GetRequiredService<FiscalConnections>().TestAsync(message.ConnectionId, ct),
            cancellationToken);
}
#pragma warning restore CA1062
