using System.Net.Mail;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Platform.Application.Tenants;

public sealed record CreateTestTenantCommand(string Name, Guid PlanId, string ShardKey, string Region, TenantAdminUser? Admin);

public sealed record CreatedTestTenant(Guid TenantId, Guid AdminUserId, string AdminEmail);

/// <summary>
/// Alta de un tenant de prueba con su administrador invitado. Solo escribe en las bases: la cuenta y el correo los
/// crea el worker al recibir la invitación por el outbox, como con cualquier otro usuario (CLAUDE.md, regla 4).
/// </summary>
internal sealed partial class TestTenantProvisioner(
    ITenantRepository tenants,
    ITenantAdministratorInviter administrators,
    ITenantResolutionCache cache,
    TimeProvider clock,
    ILogger<TestTenantProvisioner> logger)
{
    public async Task<Result<CreatedTestTenant>> CreateAsync(CreateTestTenantCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.Admin is not { } admin || !IsComplete(admin))
        {
            return Result.Failure<CreatedTestTenant>(PlatformErrors.AdminInvalid);
        }

        var registered = Tenant.Register(command.Name, command.PlanId, command.ShardKey, command.Region, isTest: true);
        if (registered.IsFailure)
        {
            return Result.Failure<CreatedTestTenant>(registered.Error);
        }

        if (!await tenants.ShardExistsAsync(command.ShardKey, cancellationToken))
        {
            return Result.Failure<CreatedTestTenant>(PlatformErrors.ShardNotFound);
        }

        if (!await tenants.PlanExistsAsync(command.PlanId, cancellationToken))
        {
            return Result.Failure<CreatedTestTenant>(SubscriptionErrors.PlanNotFound);
        }

        var tenant = registered.Value;
        tenant.Activate();
        await tenants.AddAsync(tenant, Subscription.Start(command.PlanId, clock.GetUtcNow()), cancellationToken);

        // Otra base (el shard): no cabe en la transacción anterior. Sin administrador nadie podría entrar, así que si falla
        // el tenant queda suspendido. CancellationToken.None: si el cliente se va a mitad, el estado debe quedar coherente.
        Guid adminId;
        try
        {
            adminId = await administrators.InviteAsync(tenant.Id, admin, CancellationToken.None);
        }
        catch
        {
            tenant.Suspend();
            await tenants.UpdateAsync(tenant, CancellationToken.None);
            cache.Invalidate(tenant.Id);
            throw;
        }

        LogProvisioned(logger, tenant.Id, tenant.ShardKey);
        return Result.Success(new CreatedTestTenant(tenant.Id, adminId, admin.Email));
    }

    private static bool IsComplete(TenantAdminUser admin) =>
        MailAddress.TryCreate(admin.Email, out _) &&
        !string.IsNullOrWhiteSpace(admin.FirstName) &&
        !string.IsNullOrWhiteSpace(admin.LastName);

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Tenant de prueba {TenantId} activo en el shard {ShardKey}.")]
    private static partial void LogProvisioned(ILogger logger, Guid tenantId, string shardKey);
}
