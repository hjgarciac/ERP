using Erp.BuildingBlocks.Tenancy;
using Erp.IntegrationTests.Support;
using Erp.Migrator;
using Erp.Modules.Identity.Contracts.Users;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.IntegrationTests.Inventory;

public sealed class DevelopmentStockSeederTests(PostgresFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_sample_stock_is_created_once_with_or_without_a_branch(bool hasBranch)
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = await fixture.CreateTenantAsync(plan: "sme");
        var stock = hasBranch ? await InventoryScenario.CreateAsync(fixture, tenant) : null;
        var seeder = new DevelopmentStockSeeder(
            fixture.AppServices.GetRequiredService<TenantScopeFactory>(),
            Options.Create(new MigratorSettings
            {
                DevelopmentTenant = new()
                {
                    Id = tenant, Name = "Desarrollo", ShardKey = PostgresFixture.Shard1,
                    Administrator = new TenantAdministrator(Guid.NewGuid(), "dev@example.test", "Dev", "Local"),
                },
            }));

        (await seeder.SeedAsync(ct)).ShouldBeTrue();
        (await seeder.SeedAsync(ct)).ShouldBeFalse();

        stock ??= await InventoryScenario.CreateAsync(fixture, tenant);
        (await stock.ScalarAsync<decimal>("SELECT sum(on_hand) FROM inventory.stock_balance")).ShouldBe(314);
        (await stock.ScalarAsync<decimal>("SELECT sum(reserved) FROM inventory.stock_balance")).ShouldBe(15);
        (await stock.ScalarAsync<long>("SELECT count(*) FROM organization.branch")).ShouldBe(hasBranch ? 2 : 3);
        (await stock.FindMismatchesAsync()).ShouldBeEmpty();
    }
}
