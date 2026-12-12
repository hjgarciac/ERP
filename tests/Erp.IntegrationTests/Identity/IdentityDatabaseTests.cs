using Dapper;
using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Migrator;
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
        var seed = new MigratorSettings.DevelopmentTenantSeed
        {
            Id = Guid.CreateVersion7(),
            Name = "Desarrollo",
            ShardKey = PostgresFixture.Shard1,
            Administrator = new TenantAdministrator(Guid.NewGuid(), $"s{Guid.NewGuid():N}@example.test", "Dev", "Local"),
        };
        var seeder = new DevelopmentTenantSeeder(
            fixture.AppServices.GetRequiredService<TenantScopeFactory>(),
            ErpServices.Configuration(new Dictionary<string, string?> { ["ConnectionStrings:Platform"] = fixture.CatalogOwnerConnectionString }),
            Options.Create(new MigratorSettings { DevelopmentTenant = seed }));

        (await seeder.SeedAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();
        (await seeder.SeedAsync(TestContext.Current.CancellationToken)).ShouldBeTrue();

        await using var connection = await fixture.OpenAppConnectionAsync(seed.Id);
        (await connection.QueryAsync<(Guid Subject, bool IsAdministrator)>(
            "SELECT keycloak_subject, is_administrator FROM identity.app_user")).ShouldBe([(seed.Administrator.Subject, true)]);
    }
}
