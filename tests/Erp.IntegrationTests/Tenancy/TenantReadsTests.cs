using Erp.BuildingBlocks.Persistence;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Domain.Products;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Tenancy;

/// <summary>Lecturas sin transacción en modo sesión, y lo leído hace un momento en la misma petición.</summary>
public sealed class TenantReadsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(TenantSessionMode.Session, false)]
    [InlineData(TenantSessionMode.TransactionPooler, true)]
    public async Task A_read_opens_a_transaction_only_behind_a_transaction_pooler(TenantSessionMode mode, bool transactional)
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant);
        await fixture.SeedProductAsync(Guid.CreateVersion7());
        await using var services = fixture.BuildAppServices(mode);
        await using var scope = fixture.CreateScope(tenant, services: services);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        var (count, inTransaction) = await db.ReadInTenantAsync(
            async ct => (await db.Products.IgnoreQueryFilters().CountAsync(ct), db.Database.CurrentTransaction is not null), Ct);

        count.ShouldBe(1, "RLS sigue limitando al tenant.");
        inTransaction.ShouldBe(transactional);
        db.Database.CurrentTransaction.ShouldBeNull();
        db.Database.GetDbConnection().State.ShouldBe(System.Data.ConnectionState.Closed);
    }

    [Fact]
    public async Task A_failed_read_returns_its_connection()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();

        await Should.ThrowAsync<TimeoutException>(() => db.ReadInTenantAsync<int>(_ => throw new TimeoutException(), Ct));

        db.Database.GetDbConnection().State.ShouldBe(System.Data.ConnectionState.Closed);
    }

    [Fact]
    public async Task A_read_inside_a_transaction_sees_what_it_has_not_committed_yet()
    {
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        db.Products.Add(CatalogTestData.NewProduct());
        await db.SaveChangesAsync(Ct);

        (await db.ReadInTenantAsync(ct => db.Products.CountAsync(ct), Ct)).ShouldBe(1);
        db.Database.CurrentTransaction.ShouldNotBeNull();
    }

    [Fact]
    public async Task What_was_just_read_is_not_read_again_until_something_is_saved_or_a_transaction_begins()
    {
        var tenant = Guid.CreateVersion7();
        var first = await fixture.SeedProductAsync(tenant, sku: "UNO");
        var second = await fixture.SeedProductAsync(tenant, sku: "DOS");
        await using var scope = fixture.CreateScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var recent = new RecentReads<Guid, Product>(db);
        var asked = new List<int>();

        (await ReadAsync(first.Id)).ShouldBe(["UNO"]);
        (await ReadAsync(first.Id, first.Id)).ShouldBe(["UNO"]);
        asked.ShouldBe([1], "Lo que ya se leyó no se pide.");

        var missing = Guid.CreateVersion7();
        (await ReadAsync(second.Id, missing, first.Id)).ShouldBe(["DOS", "UNO"]);
        (await ReadAsync(missing)).ShouldBeEmpty();
        asked.ShouldBe([1, 2], "Solo lo que falta, y lo que no existe tampoco se vuelve a pedir.");

        db.Products.Add(CatalogTestData.NewProduct());
        await db.SaveChangesAsync(Ct);
        await ReadAsync(first.Id);
        asked.ShouldBe([1, 2, 1], "Al guardar se olvida todo.");

        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        await ReadAsync(first.Id);
        asked.ShouldBe([1, 2, 1, 1], "Dentro de una transacción se lee lo que hay.");

        async Task<IEnumerable<string>> ReadAsync(params Guid[] ids) =>
            (await recent.GetManyAsync(
                ids,
                async (wanted, ct) =>
                {
                    asked.Add(wanted.Count);
                    return await db.Products.AsNoTracking().Where(p => wanted.Contains(p.Id)).ToListAsync(ct);
                },
                p => p.Id,
                Ct)).Select(p => p.Sku);
    }
}
