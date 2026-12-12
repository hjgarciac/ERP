using Dapper;
using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Messaging;
using Erp.BuildingBlocks.Persistence;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Modules.Identity.Application;
using Erp.Modules.Identity.Application.Events;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Application.Security;
using Erp.Modules.Identity.Application.Users;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Domain.Users;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Identity;

/// <summary>Trabajo del worker (sincronización y eventos) sobre PostgreSQL real y un proveedor de identidad en memoria.</summary>
public sealed class UserSynchronizerTests : IAsyncDisposable
{
    private readonly PostgresFixture _fixture;
    private readonly FakeIdentityProvider _provider = new();
    private readonly RecordingPublisher _published = new();
    private readonly ServiceProvider _services;

    public UserSynchronizerTests(PostgresFixture fixture)
    {
        _fixture = fixture;
        var services = ErpServices.Application(
            ErpServices.Configuration(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{PersistenceServiceCollectionExtensions.PlatformConnectionStringName}"] = fixture.CatalogAppConnectionString,
            }),
            fixture.DataProtection);
        services.AddSingleton<IIdentityProvider>(_provider);
        services.AddSingleton<IIntegrationEventPublisher>(_published);
        services.AddSingleton<SecurityEventImport>();
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IUserSynchronizer Synchronizer => _services.GetRequiredService<IUserSynchronizer>();

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    [Fact]
    public async Task An_invitation_creates_the_account_links_it_and_sends_one_email_even_if_the_message_repeats()
    {
        var tenant = await _fixture.CreateTenantAsync();
        var userId = await InviteAsync(tenant);

        await Synchronizer.SyncAsync(tenant, userId, Ct);
        await Synchronizer.SyncAsync(tenant, userId, Ct);

        var user = await ReadAsync(tenant, userId);
        user.SyncStatus.ShouldBe(IdentitySyncStatus.Synced);
        var subject = user.KeycloakSubject.ShouldNotBeNull();
        _provider.Accounts.ShouldHaveSingleItem().Key.ShouldBe(subject);
        _provider.Accounts[subject].Account.TenantId.ShouldBe(tenant);
        _provider.Accounts[subject].State.ShouldBe(new AccountState(true, "es-CO", MfaRequired: false));
        _provider.Invitations.ShouldBe([(subject, false)]);
    }

    [Fact]
    public async Task Requiring_mfa_reaches_every_user_of_the_tenant_and_only_them()
    {
        var (tenant, other) = (await _fixture.CreateTenantAsync(), await _fixture.CreateTenantAsync());
        var users = new[] { await InviteAsync(tenant), await InviteAsync(tenant) };
        var foreign = await InviteAsync(other);
        foreach (var id in users)
        {
            await Synchronizer.SyncAsync(tenant, id, Ct);
        }

        await Synchronizer.SyncAsync(other, foreign, Ct);

        await _services.GetRequiredService<TenantScopeFactory>().ExecuteAsync(
            tenant, (scope, ct) => scope.GetRequiredService<SecurityPolicies>().RequireMfaAsync(true, ct), Ct);
        await Synchronizer.SyncAllAsync(tenant, Ct);
        // Lo que haría el worker con los mensajes resultantes.
        foreach (var message in _published.Events.OfType<UserChanged>())
        {
            await Synchronizer.SyncAsync(tenant, message.UserId, Ct);
        }

        foreach (var id in users)
        {
            _provider.Accounts[(await ReadAsync(tenant, id)).KeycloakSubject!.Value].State!.MfaRequired.ShouldBeTrue();
        }

        _provider.Accounts[(await ReadAsync(other, foreign)).KeycloakSubject!.Value].State!.MfaRequired.ShouldBeFalse();
        var late = await InviteAsync(tenant);
        await Synchronizer.SyncAsync(tenant, late, Ct);
        _provider.Invitations.Last().ConfigureMfa.ShouldBeTrue("A quien se invita después también se le pide.");
    }

    [Fact]
    public async Task A_policy_change_in_a_large_tenant_is_split_into_one_message_per_user_without_calling_the_provider()
    {
        // Wolverine cancela un mensaje a los 60 s: aplicar la política a miles de cuentas en uno solo no terminaría.
        var (tenant, other) = (await _fixture.CreateTenantAsync(), await _fixture.CreateTenantAsync());
        var users = await IdentityTestData.InTenantAsync(_services, tenant, async repository =>
        {
            var created = Enumerable.Range(0, UserSynchronizer.BatchSize + 1).Select(_ => NewInvitation()).ToList();
            created.ForEach(repository.Add);
            await repository.SaveChangesAsync(Ct);
            return created.ConvertAll(u => u.Id);
        });
        await InviteAsync(other);
        _provider.Down = true;

        await Synchronizer.SyncAllAsync(tenant, Ct);

        _published.Events.OfType<UserChanged>().Select(e => e.UserId).ShouldBe(users, ignoreOrder: true);
    }

    [Fact]
    public async Task Blocking_disables_the_account_and_closes_its_sessions()
    {
        var tenant = await _fixture.CreateTenantAsync();
        var userId = await InviteAsync(tenant);
        await Synchronizer.SyncAsync(tenant, userId, Ct);
        var subject = (await ReadAsync(tenant, userId)).KeycloakSubject!.Value;
        _provider.AddSession(subject);

        await ChangeAsync(tenant, userId, user => user.Block(DateTimeOffset.UtcNow));
        await Synchronizer.SyncAsync(tenant, userId, Ct);

        _provider.Accounts[subject].State!.Enabled.ShouldBeFalse();
        _provider.Sessions.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_block_that_arrives_while_an_older_state_is_being_applied_is_not_lost()
    {
        var tenant = await _fixture.CreateTenantAsync();
        var userId = await InviteAsync(tenant);
        _provider.DuringApply = () => ChangeAsync(tenant, userId, user => user.Block(DateTimeOffset.UtcNow));

        await Synchronizer.SyncAsync(tenant, userId, Ct);

        var subject = (await ReadAsync(tenant, userId)).KeycloakSubject!.Value;
        _provider.Accounts[subject].State!.Enabled.ShouldBeFalse();
        _provider.Invitations.ShouldBeEmpty("A un bloqueado no se le envía la invitación.");
    }

    [Fact]
    public async Task An_email_used_by_another_tenant_marks_the_user_as_failed_without_touching_that_account()
    {
        var (tenant, other) = (await _fixture.CreateTenantAsync(), await _fixture.CreateTenantAsync());
        var email = $"compartido{Guid.NewGuid():N}@example.test";
        var owner = await InviteAsync(other, email);
        await Synchronizer.SyncAsync(other, owner, Ct);

        var userId = await InviteAsync(tenant, email);
        await Synchronizer.SyncAsync(tenant, userId, Ct);

        var user = await ReadAsync(tenant, userId);
        (user.SyncStatus, user.SyncError, user.KeycloakSubject).ShouldBe((IdentitySyncStatus.Failed, IdentityErrors.EmailUnavailable.Code, null));
        _provider.Invitations.Count.ShouldBe(1);
    }

    [Fact]
    public async Task If_the_provider_is_down_the_message_fails_so_that_it_is_retried()
    {
        var tenant = await _fixture.CreateTenantAsync();
        var userId = await InviteAsync(tenant);
        _provider.Down = true;

        await Should.ThrowAsync<IdentityProviderException>(() => Synchronizer.SyncAsync(tenant, userId, Ct));

        (await ReadAsync(tenant, userId)).SyncStatus.ShouldBe(IdentitySyncStatus.Pending);
    }

    [Fact]
    public async Task Identity_provider_events_are_copied_once_to_the_security_log_of_each_tenant()
    {
        var import = _services.GetRequiredService<SecurityEventImport>();
        await import.RunAsync(Ct); // Fija el punto de partida.
        var (tenantA, tenantB) = (await _fixture.CreateTenantAsync(), await _fixture.CreateTenantAsync());
        var (userA, userB) = (await SyncedSubjectAsync(tenantA), await SyncedSubjectAsync(tenantB));
        var now = DateTimeOffset.UtcNow;
        _provider.Events.AddRange(
        [
            Event(now, "LOGIN", userA),
            Event(now.AddMilliseconds(1), "LOGIN_ERROR", userB, "invalid_user_credentials"),
            Event(now.AddMilliseconds(2), "LOGIN_ERROR", Guid.NewGuid(), "invalid_user_credentials"),
            Event(now.AddMilliseconds(3), "LOGIN_ERROR", subject: null, "user_not_found"),
        ]);

        (await import.RunAsync(Ct)).ShouldBe(2);
        (await import.RunAsync(Ct)).ShouldBe(0);
        // Otro worker, sin memoria de lo ya tratado: lo descarta la bitácora.
        await using var restarted = ActivatorUtilities.CreateInstance<SecurityEventImportHolder>(_services);
        (await restarted.Import.RunAsync(Ct)).ShouldBe(0);

        (await CodesAsync(tenantA)).ShouldBe([SecurityCodes.Login]);
        (await CodesAsync(tenantB)).ShouldBe([SecurityCodes.LoginFailed]);
    }

    [Fact]
    public async Task Removing_the_second_factor_asks_for_it_again_if_the_policy_requires_it()
    {
        var import = _services.GetRequiredService<SecurityEventImport>();
        await import.RunAsync(Ct);
        var tenant = await _fixture.CreateTenantAsync();
        var subject = await SyncedSubjectAsync(tenant);
        _provider.Accounts[subject] = _provider.Accounts[subject] with { State = null };
        _provider.Events.Add(Event(DateTimeOffset.UtcNow, "REMOVE_CREDENTIAL", subject, detail: ("credential_type", "otp")));

        await import.RunAsync(Ct);

        _provider.Accounts[subject].State.ShouldNotBeNull("No se volvió a aplicar el estado deseado.");
    }

    [Fact]
    public async Task A_checkpoint_only_moves_forward()
    {
        await using var scope = _services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();
        var name = $"prueba.{Guid.NewGuid():N}";
        var position = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        (await store.GetAsync(name, Ct)).ShouldBeNull();

        await store.AdvanceAsync(name, position, Ct);
        await store.AdvanceAsync(name, position.AddDays(-1), Ct);

        (await store.GetAsync(name, Ct)).ShouldBe(position);
    }

    private static AccountEvent Event(
        DateTimeOffset at, string type, Guid? subject, string? error = null, (string Key, string Value)? detail = null) =>
        new(Guid.NewGuid(), at, type, subject, null, System.Net.IPAddress.Loopback, error,
            detail is { } d ? new Dictionary<string, string> { [d.Key] = d.Value } : []);

    private async Task<Guid> SyncedSubjectAsync(Guid tenant)
    {
        var id = await InviteAsync(tenant);
        await Synchronizer.SyncAsync(tenant, id, Ct);
        return (await ReadAsync(tenant, id)).KeycloakSubject!.Value;
    }

    private static AppUser NewInvitation(string? email = null) =>
        AppUser.Invite(
            email ?? $"i{Guid.NewGuid():N}@example.test", "Ana", "Pérez",
            UserPreferences.Create("es-CO", "America/Bogota").Value, false, DateTimeOffset.UtcNow).Value;

    private async Task<Guid> InviteAsync(Guid tenant, string? email = null)
    {
        var user = NewInvitation(email);
        await IdentityTestData.InTenantAsync(_services, tenant, async users =>
        {
            users.Add(user);
            await users.SaveChangesAsync(Ct);
            return true;
        });
        return user.Id;
    }

    private Task<AppUser> ReadAsync(Guid tenant, Guid userId) => IdentityTestData.ReadUserAsync(_services, tenant, userId);

    private Task<bool> ChangeAsync(Guid tenant, Guid userId, Action<AppUser> change) =>
        IdentityTestData.InTenantAsync(_services, tenant, async users =>
        {
            change((await users.FindAsync(userId, Ct))!);
            await users.SaveChangesAsync(Ct);
            return true;
        });

    private async Task<IEnumerable<string>> CodesAsync(Guid tenant)
    {
        await using var connection = await _fixture.OpenAppConnectionAsync(tenant);
        return await connection.QueryAsync<string>("SELECT event_code FROM audit.security_log ORDER BY occurred_at");
    }

    private sealed class SecurityEventImportHolder(IServiceProvider services) : IAsyncDisposable
    {
        public SecurityEventImport Import { get; } = ActivatorUtilities.CreateInstance<SecurityEventImport>(services);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
