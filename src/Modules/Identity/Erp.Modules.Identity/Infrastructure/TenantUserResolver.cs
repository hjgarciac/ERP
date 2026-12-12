using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Tenancy;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Infrastructure;

/// <summary>
/// Busca la ficha del usuario del token en el tenant del alcance. En su primera entrada pasa de invitado a activo, y copia
/// el correo y el nombre si cambiaron en el proveedor de identidad. Recuerda el resultado unos segundos
/// (<see cref="IdentityOptions.UserCacheSeconds"/>).
/// </summary>
internal sealed partial class TenantUserResolver(
    TenantScopeFactory scopes,
    ITenantContext tenant,
    IMemoryCache cache,
    IOptions<IdentityOptions> options,
    TimeProvider clock,
    ILogger<TenantUserResolver> logger)
    : ITenantUserResolver, IUserAccessCache
{
    private const int MaxAttempts = 3;

    public async Task<TenantUserResolution> ResolveAsync(TokenIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var tenantId = tenant.TenantId ?? throw new InvalidOperationException("No hay tenant en el contexto.");
        var key = CacheKey(tenantId, identity.Subject);
        if (cache.TryGetValue(key, out TenantUserResolution? known) && known is not null)
        {
            return known;
        }

        var resolution = await LoadAsync(tenantId, identity, cancellationToken);
        if (resolution.Access != TenantUserAccess.NotRegistered && options.Value.UserCacheSeconds > 0)
        {
            cache.Set(key, resolution, TimeSpan.FromSeconds(options.Value.UserCacheSeconds));
        }

        return resolution;
    }

    public void Invalidate(Guid subject)
    {
        if (tenant.TenantId is { } tenantId)
        {
            cache.Remove(CacheKey(tenantId, subject));
        }
    }

    private async Task<TenantUserResolution> LoadAsync(Guid tenantId, TokenIdentity identity, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Alcance propio: un intento fallido no deja cambios a medias en el DbContext de la petición.
                return await scopes.ExecuteAsync(
                    tenantId, (services, ct) => LoadAsync(services, identity, ct), cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                // El navegador abre varias peticiones a la vez y todas intentan registrar la primera entrada.
            }
        }
    }

    private async Task<TenantUserResolution> LoadAsync(IServiceProvider services, TokenIdentity identity, CancellationToken cancellationToken)
    {
        var users = services.GetRequiredService<IUserRepository>();
        if (await users.FindBySubjectAsync(identity.Subject, cancellationToken) is not { } user)
        {
            return TenantUserResolution.NotRegistered;
        }

        if (user.Status == UserStatus.Blocked)
        {
            return TenantUserResolution.Blocked;
        }

        var now = clock.GetUtcNow();
        var firstOfMonth = user.RecordActivity(now);
        if (firstOfMonth)
        {
            // Con la marca del mes en la misma transacción: cada usuario se cuenta una vez al mes.
            services.GetRequiredService<IIntegrationEventPublisher>().Publish(new UserWasActive(user.Id, now));
        }

        if (user.RecordAccess(now) || firstOfMonth)
        {
            await users.SaveChangesAsync(cancellationToken);
        }

        if (user.CopyAccountDetails(identity.Email, identity.FirstName, identity.LastName))
        {
            try
            {
                await users.SaveChangesAsync(cancellationToken);
            }
            catch (DomainException ex)
            {
                // El correo nuevo ya lo tiene otra ficha (p. ej. una invitación sin enviar). No es motivo para negarle la
                // entrada; se reintentará mientras la coincidencia exista.
                LogDetailsNotCopied(logger, user.Id, ex.Error.Code);
            }
        }

        return TenantUserResolution.Allowed(new TenantUser(
            user.Id, identity.Subject, user.Email, user.DisplayName, user.Language, user.TimeZone, user.IsAdministrator));
    }

    private static (string, Guid, Guid) CacheKey(Guid tenantId, Guid subject) => ("identity.user", tenantId, subject);

    [LoggerMessage(EventId = 5301, Level = LogLevel.Warning,
        Message = "No se pudieron copiar los datos de cuenta del usuario {UserId}: {Code}.")]
    private static partial void LogDetailsNotCopied(ILogger logger, Guid userId, string code);
}
