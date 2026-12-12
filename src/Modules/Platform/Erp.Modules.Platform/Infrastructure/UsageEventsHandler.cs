using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Platform.Application.Usage;
using Erp.Modules.Platform.Contracts.Usage;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>
/// Handlers del worker que miden el uso. Piden el DbContext para que Wolverine abra su transacción: la suma y la marca de
/// "mensaje procesado" se confirman juntas y un mensaje repetido no cuenta dos veces.
/// </summary>
#pragma warning disable CA1062 // Wolverine nunca pasa nulos.
#pragma warning disable IDE0060 // El DbContext está en la firma para Wolverine.
public static class UsageEventsHandler
{
    public static Task Handle(
        UsageRecorded message, PlatformTenantDbContext db, IUsageRecorder recorder, CancellationToken cancellationToken) =>
        recorder.RecordAsync(message, cancellationToken);

    public static Task Handle(
        UserWasActive message, PlatformTenantDbContext db, IUsageRecorder recorder, CancellationToken cancellationToken) =>
        recorder.RecordActiveUserAsync(message.UserId, message.OccurredAt, cancellationToken);
}
#pragma warning restore IDE0060, CA1062
