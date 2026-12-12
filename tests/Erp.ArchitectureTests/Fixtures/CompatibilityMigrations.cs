using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.ArchitectureTests.Fixtures.CompatibilityMigrations;

// Fixtures de la regla de compatibilidad de migraciones. Solo los usa ArchitectureRulesSelfTests.
internal sealed class BreaksWithOperations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "gone", schema: "demo");
        migrationBuilder.DropColumn(name: "gone", table: "t", schema: "demo");
        migrationBuilder.RenameColumn(name: "before", table: "t", newName: "after", schema: "demo");
        migrationBuilder.AddColumn<int>(name: "required", table: "t", schema: "demo");
        migrationBuilder.AlterColumn<int>(name: "strict", table: "t", schema: "demo", nullable: false, oldClrType: typeof(int), oldNullable: true);
        migrationBuilder.AlterColumn<long>(name: "wider", table: "t", schema: "demo", type: "bigint", oldClrType: typeof(int), oldType: "integer");
    }
}

internal sealed class BreaksWithSql : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("drop table demo.gone;");
        migrationBuilder.Sql("ALTER TABLE demo.t RENAME COLUMN before TO after;");
        migrationBuilder.Sql("ALTER TABLE demo.t ALTER COLUMN strict\n SET NOT NULL;");
        migrationBuilder.Sql("ALTER TABLE demo.t ADD COLUMN fine integer NULL, ADD COLUMN required integer NOT NULL;");
    }
}

internal sealed class OnlyAdds : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "fresh", schema: "demo", columns: table => new { id = table.Column<Guid>() });
        migrationBuilder.AddColumn<int>(name: "optional", table: "t", schema: "demo", nullable: true);
        migrationBuilder.AddColumn<int>(name: "defaulted", table: "t", schema: "demo", defaultValue: 0);
        migrationBuilder.AlterColumn<int>(name: "relaxed", table: "t", schema: "demo", nullable: true, oldClrType: typeof(int));
        migrationBuilder.Sql("ALTER TABLE demo.t ADD COLUMN created_at timestamptz NOT NULL DEFAULT now();");
        migrationBuilder.EnableTenantRowLevelSecurity("demo", "t");
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "fresh", schema: "demo");
}

[ContractMigration("Ninguna versión la usa desde la 1.2.")]
internal sealed class BreaksOnPurpose : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "old", schema: "demo");
}
