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
using Erp.Modules.Platform.Application.Tenants;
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

    public async ValueTask DisposeAsync()
    {
        // El punto de lectura es uno para toda la base: cada prueba empieza sin él.
        await PostgresFixture.ExecuteAsync(
            _fixture.CatalogOwnerConnectionString,
            $"DELETE FROM infra.process_checkpoint WHERE name LIKE '{SecurityEventImport.CheckpointName}%'");
        await _services.DisposeAsync();
    }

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
    public async Task A_tenant_whose_database_fails_does_not_hold_back_the_others_and_recovers_without_losing_events()
    {
        var clock = new MovableClock();
        var import = NewImport(clock);
        await import.RunAsync(Ct);
        var (broken, healthy) = (await _fixture.CreateTenantAsync(), await _fixture.CreateTenantAsync());
        var (brokenUser, healthyUser) = (await SyncedSubjectAsync(broken), await SyncedSubjectAsync(healthy));
        var start = DateTimeOffset.UtcNow;
        var repair = await BreakSecurityLogAsync(broken);
        _provider.Events.AddRange([Event(start, "LOGIN", brokenUser), Event(start.AddMilliseconds(1), "LOGIN", healthyUser)]);

        (await import.RunAsync(Ct)).ShouldBe(1, "El tenant sano no espera al que falla.");
        (await CheckpointAsync()).ShouldBe(start.AddMilliseconds(1), TimeSpan.FromMilliseconds(0.01), "El punto de lectura común avanza.");

        // Mucho después, fuera ya del margen de relectura, y con otro proceso que no recuerda nada.
        _provider.Events.AddRange(
        [
            Event(start.AddMinutes(10), "LOGOUT", brokenUser),
            Event(start.AddMinutes(10).AddMilliseconds(1), "LOGOUT", healthyUser),
        ]);
        (await import.RunAsync(Ct)).ShouldBe(1);
        (await NewImport(clock).RunAsync(Ct)).ShouldBe(0);
        (await CodesAsync(broken)).ShouldBeEmpty();

        await repair();
        (await import.RunAsync(Ct)).ShouldBe(0, "Los reintentos se espacian: no se relee Keycloak en cada vuelta.");
        clock.Advance(TimeSpan.FromHours(1));
        (await import.RunAsync(Ct)).ShouldBe(2);
        (await import.RunAsync(Ct)).ShouldBe(0);

        (await CodesAsync(broken)).ShouldBe([SecurityCodes.Login, SecurityCodes.Logout]);
        (await CodesAsync(healthy)).ShouldBe([SecurityCodes.Login, SecurityCodes.Logout]);
    }

    [Fact]
    public async Task Events_of_a_suspended_tenant_are_recorded_too()
    {
        var import = NewImport(new MovableClock());
        await import.RunAsync(Ct);
        var tenant = await _fixture.CreateTenantAsync();
        var subject = await SyncedSubjectAsync(tenant);
        await SuspendAsync(tenant);
        _provider.Accounts[subject] = _provider.Accounts[subject] with { State = null };
        var now = DateTimeOffset.UtcNow;
        _provider.Events.AddRange(
        [
            Event(now, "LOGIN_ERROR", subject, "invalid_user_credentials"),
            Event(now.AddMilliseconds(1), "REMOVE_CREDENTIAL", subject, detail: ("credential_type", "otp")),
        ]);

        (await import.RunAsync(Ct)).ShouldBe(2);

        (await CodesAsync(tenant)).ShouldBe([SecurityCodes.LoginFailed, SecurityCodes.MfaRemoved]);
        _provider.Accounts[subject].State.ShouldNotBeNull("Al reactivarlo, la política de 2FA debe seguir aplicada.");
        await Should.ThrowAsync<TenantResolutionException>(() => ReadAsync(tenant, Guid.NewGuid()));
    }

    [Fact]
    public async Task More_events_than_a_page_are_all_imported()
    {
        var import = NewImport(new MovableClock());
        await import.RunAsync(Ct);
        var tenant = await _fixture.CreateTenantAsync();
        var subject = await SyncedSubjectAsync(tenant);
        var now = DateTimeOffset.UtcNow;
        var count = (SecurityEventImport.PageSize * 2) + 1;
        _provider.Events.AddRange(Enumerable.Range(0, count).Select(i => Event(now.AddMilliseconds(i), "LOGIN", subject)));

        (await import.RunAsync(Ct)).ShouldBe(count);

        (await CodesAsync(tenant)).Count().ShouldBe(count);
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

    private SecurityEventImport NewImport(TimeProvider clock) =>
        ActivatorUtilities.CreateInstance<SecurityEventImport>(_services, clock);

    private async Task<DateTimeOffset> CheckpointAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<ICheckpointStore>()
            .GetAsync(SecurityEventImport.CheckpointName, Ct)).ShouldNotBeNull();
    }

    /// <summary>Hace fallar la bitácora de un solo tenant, como si su base no respondiera. Devuelve cómo repararla.</summary>
    private async Task<Func<Task>> BreakSecurityLogAsync(Guid tenant)
    {
        var name = $"prueba_{tenant:N}";
        await PostgresFixture.ExecuteAsync(_fixture.OwnerConnectionString, $"""
            CREATE FUNCTION public.{name}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'caída (prueba)'; END $$;
            CREATE TRIGGER {name} BEFORE INSERT ON audit.security_log
                FOR EACH ROW WHEN (NEW.tenant_id = '{tenant}') EXECUTE FUNCTION public.{name}();
            """);
        return () => PostgresFixture.ExecuteAsync(
            _fixture.OwnerConnectionString, $"DROP TRIGGER {name} ON audit.security_log; DROP FUNCTION public.{name}();");
    }

    private async Task SuspendAsync(Guid tenant)
    {
        await PostgresFixture.ExecuteAsync(
            _fixture.CatalogOwnerConnectionString, $"UPDATE platform.tenant SET status = 'suspended' WHERE id = '{tenant}'");
        await using var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantResolutionCache>().Invalidate(tenant);
    }

    private sealed class MovableClock : TimeProvider
    {
        private TimeSpan _offset;

        public void Advance(TimeSpan by) => _offset += by;

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;
    }

    [Fact]
    public async Task A_pending_point_keeps_the_oldest_position_and_is_not_released_if_it_was_noted_again()
    {
        await using var scope = _services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ICheckpointStore>();
        var (prefix, position) = ($"prueba.{Guid.NewGuid():N}/", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        await store.HoldAsync(prefix + "a", position, Ct);
        var seen = (await store.ListAsync(prefix, Ct)).ShouldHaveSingleItem();

        await store.HoldAsync(prefix + "a", position.AddDays(1), Ct);
        await store.ReleaseAsync(seen, Ct);

        var current = (await store.ListAsync(prefix, Ct)).ShouldHaveSingleItem();
        (current.Name, current.Position).ShouldBe((prefix + "a", position));
        await store.ReleaseAsync(current, Ct);
        (await store.ListAsync(prefix, Ct)).ShouldBeEmpty();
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
