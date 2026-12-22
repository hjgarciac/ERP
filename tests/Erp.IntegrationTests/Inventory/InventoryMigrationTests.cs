using Dapper;
using Erp.IntegrationTests.Support;
using Erp.Modules.Inventory.Domain;
using Erp.Modules.Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Inventory;

/// <summary>Lo que la migración escribe a mano, que el modelo de EF no comprueba.</summary>
public sealed class InventoryMigrationTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Movements_are_partitioned_by_month_and_every_partition_is_insert_only()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();

        var partitions = (await connection.QueryAsync<string>(
            "SELECT inhrelid::regclass::text FROM pg_inherits WHERE inhparent = 'inventory.stock_movement'::regclass")).ToList();

        partitions.ShouldContain($"inventory.stock_movement_{DateTime.UtcNow:yyyyMM}");
        (await connection.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM pg_trigger WHERE tgname = 'insert_only' AND tgrelid::regclass::text = ANY(@partitions)", new { partitions }))
            .ShouldBe(partitions.Count);
    }

    [Fact]
    public async Task The_handwritten_table_has_the_columns_of_the_model()
    {
        await using var connection = await fixture.OpenOwnerConnectionAsync();
        await using var scope = fixture.CreateScope(Guid.CreateVersion7());
        var model = scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Model.FindEntityType(typeof(StockMovement))!;

        var actual = await connection.QueryAsync<string>(
            """
            SELECT a.attname || ' ' || format_type(a.atttypid, a.atttypmod) || CASE WHEN a.attnotnull THEN '' ELSE ' null' END
              FROM pg_attribute a WHERE a.attrelid = 'inventory.stock_movement'::regclass AND a.attnum > 0 AND NOT a.attisdropped
            """);

        actual.ShouldBe(
            model.GetProperties().Select(p => $"{p.GetColumnName()} {p.GetColumnType()}{(p.IsNullable ? " null" : string.Empty)}"),
            ignoreOrder: true);
    }
}
