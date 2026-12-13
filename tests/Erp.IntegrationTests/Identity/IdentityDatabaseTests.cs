using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Migrator;
using Erp.Modules.Identity.Application.IdentityProvider;
using Erp.Modules.Identity.Contracts.Users;
using Erp.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.IntegrationTests.Identity;

public sealed class IdentityDatabaseTests(PostgresFixture fixture)
{
    [Fact]
    public void Migrations_are_in_sync_with_the_model()
    {
        using var scope = fixture.CreateScope(tenantId: null);
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

        db.Database.HasPendingModelChanges().ShouldBeFalse("Falta generar una migración para cambios del modelo.");
    }

    [Fact]
    public async Task The_development_tenant_is_created_with_its_administrator_and_seeding_again_changes_nothing()
    {
        var seed = DevelopmentTenant();

        (await SeedAsync(seed)).ShouldBeTrue();
        (await SeedAsync(seed)).ShouldBeTrue();

        (await UsersAsync(seed.Id)).ShouldBe([(seed.Administrator.Subject, true)]);
    }

    [Fact]
    public async Task Seeding_the_development_tenant_keeps_the_administrator_it_already_has_although_its_account_is_another_one()
    {
        // Un realm creado antes de fijar el id de la cuenta «dev»: su ficha se enlazó con link-administrators.
        var seed = DevelopmentTenant();
        await SeedAsync(seed);
        var configured = DevelopmentTenant(seed.Id, seed.Administrator with { Subject = Guid.NewGuid() });

        (await SeedAsync(configured)).ShouldBeTrue();

        (await UsersAsync(seed.Id)).ShouldBe([(seed.Administrator.Subject, true)]);
    }

    [Fact]
    public async Task Administrators_of_tenants_created_before_user_records_existed_are_linked_only_when_there_is_no_doubt()
    {
        var ct = TestContext.Current.CancellationToken;
        var provider = new FakeIdentityProvider();
        var configuration = ErpServices.Configuration(
            new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = fixture.CatalogAppConnectionString });
        var registrations = ErpServices.Application(configuration, fixture.DataProtection);
        registrations.AddSingleton<IIdentityProvider>(provider);
        registrations.AddSingleton<AdministratorLinker>();
        await using var services = registrations.BuildServiceProvider();
        async Task<Guid> AccountAsync(Guid tenantId) =>
            (await provider.EnsureAccountAsync(new NewAccount(tenantId, $"a{Guid.NewGuid():N}@example.test", "Ana", "Pérez", "es-CO"), ct)).Value;

        var (single, suspended, empty, several, current) = (
            await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync(status: "suspended"), await fixture.CreateTenantAsync(),
            await fixture.CreateTenantAsync(), await fixture.CreateTenantAsync());
        var administrator = await AccountAsync(single);
        await AccountAsync(suspended);
        await AccountAsync(several);
        await AccountAsync(several);
        var existing = await IdentityTestData.CreateUserAsync(services, current);
        await AccountAsync(current);
        var linker = services.GetRequiredService<AdministratorLinker>();

        // La base es compartida con otras pruebas: solo se miran los tenants de esta.
        async Task<AdministratorLinkOutcome?[]> RunAsync()
        {
            var results = (await linker.RunAsync(ct)).ToDictionary(r => r.TenantId);
            return [.. new[] { single, suspended, empty, several, current }.Select(id => results[id].Outcome)];
        }

        (await RunAsync()).ShouldBe(
        [
            AdministratorLinkOutcome.Linked, AdministratorLinkOutcome.Linked, AdministratorLinkOutcome.NoAccount,
            AdministratorLinkOutcome.Ambiguous, AdministratorLinkOutcome.AlreadyHasUsers,
        ]);
        (await RunAsync())[0].ShouldBe(AdministratorLinkOutcome.AlreadyHasUsers, "Repetirlo no cambia nada.");

        (await UsersAsync(single)).ShouldBe([(administrator, true)]);
        (await UsersAsync(several)).ShouldBeEmpty();
        (await UsersAsync(current)).ShouldBe([(existing.Subject, false)]);
    }

    private static MigratorSettings.DevelopmentTenantSeed DevelopmentTenant(Guid? id = null, TenantAdministrator? administrator = null) => new()
    {
        Id = id ?? Guid.CreateVersion7(),
        Name = "Desarrollo",
        ShardKey = PostgresFixture.Shard1,
        Administrator = administrator ?? new TenantAdministrator(Guid.NewGuid(), $"s{Guid.NewGuid():N}@example.test", "Dev", "Local"),
    };

    private Task<bool> SeedAsync(MigratorSettings.DevelopmentTenantSeed seed) => new DevelopmentTenantSeeder(
        fixture.AppServices.GetRequiredService<TenantScopeFactory>(),
        ErpServices.Configuration(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = fixture.CatalogOwnerConnectionString }),
        Options.Create(new MigratorSettings { DevelopmentTenant = seed })).SeedAsync(TestContext.Current.CancellationToken);

    private async Task<IEnumerable<(Guid Subject, bool IsAdministrator)>> UsersAsync(Guid tenantId)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenantId);
        return await connection.QueryAsync<(Guid, bool)>("SELECT keycloak_subject, is_administrator FROM identity.app_user");
    }
}
