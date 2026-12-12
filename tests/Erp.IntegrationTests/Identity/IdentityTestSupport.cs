using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Identity;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Api;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Erp.Modules.Identity.Infrastructure;
using Erp.Modules.Platform.Infrastructure;
using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace Erp.IntegrationTests.Identity;

/// <summary>
/// Erp.Api con catálogo, shards y fichas de usuario reales. Son de prueba la clave que firma los tokens, el proveedor de
/// identidad (en memoria) y la publicación de eventos (se anotan; el outbox se prueba en Messaging/).
/// </summary>
/// <param name="redis">Cadena de conexión; sin ella no hay caché de permisos y se leen siempre de la base.</param>
/// <param name="withTestingModule">Añade <see cref="TestingModule"/>, con su funcionalidad incluida en el plan.</param>
/// <param name="configure">Servicios propios de la prueba, después de todo lo demás.</param>
public sealed class IdentityApiFactory(
    PostgresFixture fixture,
    TenantSessionMode sessionMode = TenantSessionMode.Session,
    string? redis = null,
    bool withTestingModule = false,
    Action<IServiceCollection>? configure = null) : ApiFactory
{
    internal FakeIdentityProvider Provider { get; } = new();

    public RecordingPublisher Published { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:Platform", fixture.CatalogAppConnectionString);
        builder.UseSetting($"{TenantConnectionOptions.SectionName}:{nameof(TenantConnectionOptions.SessionMode)}", sessionMode.ToString());
    }

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<IDataProtectionProvider>();
        services.AddSingleton(fixture.DataProtection);
        services.RemoveAll<ITenantShardResolver>();
        services.AddScoped<ITenantShardResolver>(sp => sp.GetRequiredService<CatalogTenantShardResolver>());
        services.RemoveAll<ITenantUserResolver>();
        services.AddScoped<ITenantUserResolver>(sp => sp.GetRequiredService<TenantUserResolver>());
        services.RemoveAll<IPermissionResolver>();
        services.AddScoped<IPermissionResolver>(sp => sp.GetRequiredService<EffectivePermissions>());
        services.RemoveAll<IConnectionMultiplexer>();
        if (redis is not null)
        {
            services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis));
        }

        services.AddRealLicensing();
        if (withTestingModule)
        {
            TestingModule.AddTo(services);
            var access = new InMemoryAccess();
            access.EnableEverything();
            services.RemoveAll<IEntitlements>();
            services.AddSingleton<IEntitlements>(access);
        }

        services.RemoveAll<IIdentityProvider>();
        services.AddSingleton<IIdentityProvider>(Provider);
        services.RemoveAll<IIntegrationEventPublisher>();
        services.AddSingleton<IIntegrationEventPublisher>(Published);
        configure?.Invoke(services);
    }

    /// <summary>Cliente HTTP con un token del usuario.</summary>
    internal HttpClient ClientFor(TestUser user, string? sessionId = null)
    {
        var client = CreateClient();
        var claims = new Dictionary<string, object> { ["email"] = user.Email };
        if (sessionId is not null)
        {
            claims["sid"] = sessionId;
        }

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", CreateToken(user.Subject, user.TenantId, extraClaims: claims));
        return client;
    }
}

internal sealed record TestUser(Guid TenantId, Guid Id, Guid Subject, string Email);

internal static class IdentityTestData
{
    /// <summary>Ficha con cuenta ya enlazada, en estado invitado hasta su primera petición.</summary>
    public static async Task<TestUser> CreateUserAsync(
        IServiceProvider services, Guid tenantId, bool administrator = false, string name = "Usuario", string? email = null, bool active = true)
    {
        var subject = Guid.NewGuid();
        email ??= $"u{subject:N}@example.test";
        var user = AppUser.Register(
            subject, email, name, "Prueba", UserPreferences.Create("es-CO", "America/Bogota").Value, administrator).Value;
        if (active)
        {
            user.RecordAccess(DateTimeOffset.UtcNow);
        }

        await InTenantAsync(services, tenantId, async users =>
        {
            users.Add(user);
            await users.SaveChangesAsync(CancellationToken.None);
            return true;
        });
        return new TestUser(tenantId, user.Id, subject, email);
    }

    public static Task<AppUser> ReadUserAsync(IServiceProvider services, Guid tenantId, Guid userId) =>
        InTenantAsync(services, tenantId, async users => (await users.FindAsync(userId, CancellationToken.None)).ShouldNotBeNull());

    public static Task<T> InTenantAsync<T>(IServiceProvider services, Guid tenantId, Func<IUserRepository, Task<T>> work) =>
        services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenantId, (scope, _) => work(scope.GetRequiredService<IUserRepository>()), CancellationToken.None);

    public static Task<Guid> RegisterAdministratorAsync(IServiceProvider services, Guid tenantId, TenantAdministrator administrator) =>
        services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenantId,
            (scope, ct) => scope.GetRequiredService<IIdentityUsersApi>().RegisterAdministratorAsync(administrator, ct),
            CancellationToken.None);
}

public sealed class RecordingPublisher : IIntegrationEventPublisher
{
    public ConcurrentQueue<IIntegrationEvent> Events { get; } = new();

    public void Publish(IIntegrationEvent integrationEvent) => Events.Enqueue(integrationEvent);
}

/// <summary>Proveedor de identidad en memoria.</summary>
internal sealed class FakeIdentityProvider : IIdentityProvider
{
    public ConcurrentDictionary<Guid, FakeAccount> Accounts { get; } = new();

    public ConcurrentDictionary<string, (Guid Subject, AccountSession Session)> Sessions { get; } = new();

    public List<AccountEvent> Events { get; } = [];

    public ConcurrentQueue<(Guid Subject, bool ConfigureMfa)> Invitations { get; } = new();

    public bool Down { get; set; }

    /// <summary>Se ejecuta mientras se aplica un estado (para simular cambios simultáneos).</summary>
    public Func<Task>? DuringApply { get; set; }

    public string AddSession(Guid subject)
    {
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow;
        Sessions[id] = (subject, new AccountSession(id, "203.0.113.7", now.AddMinutes(-Sessions.Count), now));
        return id;
    }

    public Task<Result<Guid>> EnsureAccountAsync(NewAccount account, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        if (Accounts.FirstOrDefault(a => a.Value.Account.Email == account.Email) is { Value: { } existing } found)
        {
            return Task.FromResult(existing.Account.TenantId == account.TenantId
                ? Result.Success(found.Key)
                : Result.Failure<Guid>(IdentityErrors.EmailUnavailable));
        }

        var subject = Guid.NewGuid();
        Accounts[subject] = new FakeAccount(account, null);
        return Task.FromResult(Result.Success(subject));
    }

    public async Task<Result> ApplyAsync(Guid subject, AccountState state, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        if (!Accounts.TryGetValue(subject, out var account))
        {
            return Result.Failure(IdentityErrors.AccountMissing);
        }

        Accounts[subject] = account with { State = state };
        if (DuringApply is { } hook)
        {
            DuringApply = null;
            await hook();
        }

        return Result.Success();
    }

    public Task SendInvitationAsync(Guid subject, bool configureMfa, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        Invitations.Enqueue((subject, configureMfa));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AccountSession>> ListSessionsAsync(Guid subject, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult<IReadOnlyList<AccountSession>>([.. Sessions.Values.Where(s => s.Subject == subject).Select(s => s.Session)]);
    }

    public Task EndSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        Sessions.TryRemove(sessionId, out _);
        return Task.CompletedTask;
    }

    public async Task EndAllSessionsAsync(Guid subject, CancellationToken cancellationToken)
    {
        foreach (var session in await ListSessionsAsync(subject, cancellationToken))
        {
            Sessions.TryRemove(session.Id, out _);
        }
    }

    public Task<IReadOnlyList<AccountEvent>> ListEventsAsync(DateTimeOffset from, int skip, int take, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult<IReadOnlyList<AccountEvent>>(
            [.. Events.Where(e => e.OccurredAt >= from).OrderBy(e => e.OccurredAt).Skip(skip).Take(take)]);
    }

    public Task<Guid?> FindTenantAsync(Guid subject, CancellationToken cancellationToken) =>
        Task.FromResult(Accounts.TryGetValue(subject, out var account) ? account.Account.TenantId : (Guid?)null);

    public Task<IReadOnlyList<ExistingAccount>> ListEnabledAccountsAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        ThrowIfDown();
        return Task.FromResult<IReadOnlyList<ExistingAccount>>([.. Accounts
            .Where(a => a.Value.Account.TenantId == tenantId && a.Value.State is not { Enabled: false })
            .Select(a => new ExistingAccount(a.Key, a.Value.Account.Email, a.Value.Account.FirstName, a.Value.Account.LastName))]);
    }

    private void ThrowIfDown()
    {
        if (Down)
        {
            throw new IdentityProviderException("Caído (prueba).");
        }
    }
}

internal sealed record FakeAccount(NewAccount Account, AccountState? State);
