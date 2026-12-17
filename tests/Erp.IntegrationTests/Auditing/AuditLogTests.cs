using System.Net;
using System.Text.Json;
using Dapper;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Identity;
using Erp.IntegrationTests.Catalog;
using Erp.IntegrationTests.Support;
using Erp.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Erp.IntegrationTests.Auditing;

/// <summary><c>audit.audit_log</c>: una fila por entidad cambiada, en la misma transacción que el cambio.</summary>
public sealed class AuditLogTests(PostgresFixture fixture)
{
    private const string SelectSql = """
        SELECT action, module, entity_type AS EntityType, entity_id AS EntityId, changes::text AS Changes, user_id AS UserId,
               host(ip_address) AS Ip, correlation_id AS CorrelationId
          FROM audit.audit_log ORDER BY occurred_at, id
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_update_and_delete_are_logged_with_the_changed_fields_user_ip_and_correlation()
    {
        var tenant = Guid.CreateVersion7();
        var product = CatalogTestData.NewProduct("SKU-1", "Antes");
        await using (var scope = fixture.CreateScope(tenant))
        {
            scope.ServiceProvider.GetRequiredService<IRequestInfoInitializer>().Set("corr-audit", IPAddress.Parse("203.0.113.7"));
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            db.Products.Add(product);
            await db.SaveChangesAsync(Ct);
            product.Rename("Después");
            await db.SaveChangesAsync(Ct);
            db.Products.Remove(product);
            await db.SaveChangesAsync(Ct);
        }

        var rows = await ReadAsync(tenant);

        rows.Select(r => r.Action).ShouldBe(["created", "updated", "deleted"]);
        rows.ShouldAllBe(r => r.Module == "catalog" && r.EntityType == "Product" && r.EntityId == product.Id.ToString());
        rows.ShouldAllBe(r => r.UserId == SystemUser.Id && r.Ip == "203.0.113.7" && r.CorrelationId == "corr-audit");
        ShouldBeJson(rows[0].Changes, """
            {"sku":{"new":"SKU-1"},"name":{"new":"Antes"},"type":{"new":"stockable"},"base_unit":{"new":"unit"},"costing_method":{"new":"average"},"attributes":{"new":"[]"},
            "tracks_lots":{"new":false},"tracks_serials":{"new":false},"tracks_expiry":{"new":false},"is_weighable":{"new":false},"is_active":{"new":true}}
            """);
        ShouldBeJson(rows[1].Changes, """{"name":{"old":"Antes","new":"Después"}}""");
        ShouldBeJson(rows[2].Changes, """
            {"sku":{"old":"SKU-1"},"name":{"old":"Después"},"type":{"old":"stockable"},"base_unit":{"old":"unit"},"costing_method":{"old":"average"},"attributes":{"old":"[]"},
            "tracks_lots":{"old":false},"tracks_serials":{"old":false},"tracks_expiry":{"old":false},"is_weighable":{"old":false},"is_active":{"old":true}}
            """);
    }

    [Fact]
    public async Task Failed_save_leaves_no_audit_and_the_corrected_retry_is_logged_once()
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant, "SKU-1");
        await using var scope = fixture.CreateScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var duplicate = CatalogTestData.NewProduct("SKU-1");
        db.Products.Add(duplicate);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        (await ReadAsync(tenant)).Count.ShouldBe(1);

        db.Entry(duplicate).State = EntityState.Detached;
        db.Products.Add(CatalogTestData.NewProduct("SKU-2"));
        await db.SaveChangesAsync(Ct);

        (await ReadAsync(tenant)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Saving_without_real_changes_logs_nothing()
    {
        var tenant = Guid.CreateVersion7();
        var seeded = await fixture.SeedProductAsync(tenant);
        await using var scope = fixture.CreateScope(tenant);
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var product = await db.Products.SingleAsync(p => p.Id == seeded.Id, Ct);
        product.Rename(product.Name);

        await db.SaveChangesAsync(Ct);

        (await ReadAsync(tenant)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Another_tenant_cannot_read_or_forge_entries()
    {
        var (owner, intruder) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await fixture.SeedProductAsync(owner);
        (await ReadAsync(intruder)).ShouldBeEmpty();

        await using var connection = await fixture.OpenAppConnectionAsync(intruder);
        var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(
            """
            INSERT INTO audit.audit_log (tenant_id, occurred_at, id, user_id, action, module, entity_type, entity_id, changes, correlation_id)
            VALUES (@owner, now(), @id, @id, 'created', 'catalog', 'Product', 'x', '{}', 'x')
            """,
            new { owner, id = Guid.CreateVersion7() }));
        error.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
    }

    [Theory]
    [InlineData("audit_log", "UPDATE audit.audit_log SET module = 'x' WHERE tenant_id = @tenant")]
    [InlineData("audit_log", "DELETE FROM audit.audit_log WHERE tenant_id = @tenant")]
    public async Task Entries_cannot_be_changed_or_deleted_even_by_the_table_owner(string table, string sql)
    {
        var tenant = Guid.CreateVersion7();
        await fixture.SeedProductAsync(tenant);
        await using var app = await fixture.OpenAppConnectionAsync(tenant);
        await using var owner = await fixture.OpenOwnerConnectionAsync();

        foreach (var connection in new[] { app, owner })
        {
            var error = await Should.ThrowAsync<PostgresException>(() => connection.ExecuteAsync(sql, new { tenant }));
            error.SqlState.ShouldBe(PostgresErrors.InsufficientPrivilege);
            error.MessageText.ShouldContain(table);
        }

        (await ReadAsync(tenant)).Count.ShouldBe(1);
    }

    private async Task<List<AuditRow>> ReadAsync(Guid tenant)
    {
        await using var connection = await fixture.OpenAppConnectionAsync(tenant);
        return [.. await connection.QueryAsync<AuditRow>(SelectSql)];
    }

    private static void ShouldBeJson(string actual, string expected)
    {
        using var left = JsonDocument.Parse(actual);
        using var right = JsonDocument.Parse(expected);
        JsonElement.DeepEquals(left.RootElement, right.RootElement).ShouldBeTrue(actual);
    }

#pragma warning disable CA1812 // Dapper la instancia por reflexión.
    private sealed record AuditRow(
        string Action, string Module, string EntityType, string EntityId, string Changes, Guid UserId, string? Ip, string CorrelationId);
#pragma warning restore CA1812
}
