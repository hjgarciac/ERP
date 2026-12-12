using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Erp.ArchitectureTests.Fixtures.TenantMigrations;

// Fixtures de la regla de RLS en migraciones. Solo los usa ArchitectureRulesSelfTests.
internal sealed class CreatesTenantTableWithoutPolicy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "leaky",
            schema: "demo",
            columns: table => new { tenant_id = table.Column<Guid>(), id = table.Column<Guid>() });
}

internal sealed class AddsTenantColumnWithRlsButNotForced : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(name: "tenant_id", schema: "demo", table: "half");
        migrationBuilder.Sql("ALTER TABLE \"demo\".\"half\" ENABLE ROW LEVEL SECURITY;");
        migrationBuilder.Sql(
            "CREATE POLICY tenant_isolation ON \"demo\".\"half\" USING (tenant_id = current_setting('app.tenant_id')::uuid) " +
            "WITH CHECK (tenant_id = current_setting('app.tenant_id')::uuid);");
    }
}

internal sealed class CreatesTenantTableWithPolicy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "safe",
            schema: "demo",
            columns: table => new { tenant_id = table.Column<Guid>(), id = table.Column<Guid>() });
        migrationBuilder.EnableTenantRowLevelSecurity("demo", "safe");
    }
}
