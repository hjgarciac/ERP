using System.Security.Cryptography;
using Erp.Modules.Platform.Domain.Tenants;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.Platform.Application.Tenants;

public sealed record CreateTestTenantCommand(string Name, Guid PlanId, string ShardKey, string Region, TenantAdminUser? Admin);

/// <summary>Resultado del alta. La contraseña temporal solo se devuelve aquí, una vez.</summary>
public sealed record CreatedTestTenant(Guid TenantId, Guid AdminUserId, string AdminUsername, string TemporaryPassword);

/// <summary>
/// Alta de un tenant de prueba con su administrador en el proveedor de identidad. La llamada externa va FUERA de
/// toda transacción de base de datos (CLAUDE.md, regla 4) y el estado del tenant refleja el avance:
/// <c>provisioning</c> (confirmado antes de llamar) → <c>active</c> o <c>provisioning_failed</c>.
/// TODO: pasar a outbox + worker (Wolverine) cuando exista la persistencia de mensajes.
/// </summary>
internal sealed partial class TestTenantProvisioner(
    ITenantRepository tenants,
    IIdentityProvisioning identity,
    ITenantAdministratorRegistrar administrators,
    ITenantResolutionCache cache,
    ILogger<TestTenantProvisioner> logger)
{
    public async Task<Result<CreatedTestTenant>> CreateAsync(CreateTestTenantCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!IsComplete(command.Admin))
        {
            return Result.Failure<CreatedTestTenant>(PlatformErrors.AdminInvalid);
        }

        var registered = Tenant.Register(command.Name, command.PlanId, command.ShardKey, command.Region);
        if (registered.IsFailure)
        {
            return Result.Failure<CreatedTestTenant>(registered.Error);
        }

        if (!await tenants.ShardExistsAsync(command.ShardKey, cancellationToken))
        {
            return Result.Failure<CreatedTestTenant>(PlatformErrors.ShardNotFound);
        }

        // 1. El tenant queda registrado (sin poder usarse) antes de tocar el proveedor externo.
        var tenant = registered.Value;
        tenants.Add(tenant);
        await tenants.SaveChangesAsync(cancellationToken);

        // 2. Llamada externa, sin transacción abierta. CancellationToken.None: si el cliente se va a mitad, el estado
        //    final debe quedar escrito de todos modos.
        var password = GenerateTemporaryPassword();
        var admin = await identity.CreateTenantAdminAsync(tenant.Id, command.Admin!, password, CancellationToken.None);
        if (admin.IsFailure)
        {
            tenant.MarkProvisioningFailed();
            await tenants.SaveChangesAsync(CancellationToken.None);
            LogProvisioningFailed(logger, tenant.Id, admin.Error.Code);
            return Result.Failure<CreatedTestTenant>(admin.Error);
        }

        // 3. Activación. Si no se puede guardar, se compensa borrando el usuario para no dejarlo apuntando a un tenant
        //    que no está activo.
        try
        {
            tenant.Activate();
            await tenants.SaveChangesAsync(CancellationToken.None);
        }
        catch
        {
            await identity.DeleteUserAsync(admin.Value, CancellationToken.None);
            throw;
        }

        cache.Invalidate(tenant.Id);

        // 4. Ficha del administrador en el shard (otra base: no cabe en la transacción anterior). Sin ella nadie podría
        //    entrar, así que si falla el tenant queda suspendido.
        try
        {
            await administrators.RegisterAsync(tenant.Id, admin.Value, command.Admin!, CancellationToken.None);
        }
        catch
        {
            await identity.DeleteUserAsync(admin.Value, CancellationToken.None);
            tenant.Suspend();
            await tenants.SaveChangesAsync(CancellationToken.None);
            cache.Invalidate(tenant.Id);
            throw;
        }

        LogProvisioned(logger, tenant.Id, tenant.ShardKey);
        return Result.Success(new CreatedTestTenant(tenant.Id, admin.Value, command.Admin!.Username, password));
    }

    private static bool IsComplete(TenantAdminUser? admin) =>
        admin is not null &&
        !string.IsNullOrWhiteSpace(admin.Username) &&
        !string.IsNullOrWhiteSpace(admin.Email) &&
        !string.IsNullOrWhiteSpace(admin.FirstName) &&
        !string.IsNullOrWhiteSpace(admin.LastName);

    /// <summary>24 caracteres aleatorios con mayúscula, minúscula, dígito y símbolo (políticas de contraseña habituales).</summary>
    internal static string GenerateTemporaryPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnopqrstuvwxyz";
        const string digits = "23456789";
        const string symbols = "!@#$%*-_=+";
        const string all = upper + lower + digits + symbols;
        var chars = new char[24];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        for (var i = 4; i < chars.Length; i++)
        {
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }

    [LoggerMessage(EventId = 3001, Level = LogLevel.Information, Message = "Tenant de prueba {TenantId} activo en el shard {ShardKey}.")]
    private static partial void LogProvisioned(ILogger logger, Guid tenantId, string shardKey);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Warning, Message = "Tenant de prueba {TenantId}: falló el alta del administrador ({Code}).")]
    private static partial void LogProvisioningFailed(ILogger logger, Guid tenantId, string code);
}
