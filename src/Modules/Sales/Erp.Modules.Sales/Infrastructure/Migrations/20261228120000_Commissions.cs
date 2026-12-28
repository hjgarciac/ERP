using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Sales.Infrastructure.Migrations
{
    /// <summary>Porcentajes de comisión y su libro de movimientos (ADR-0037).</summary>
    public partial class Commissions : Migration
    {
        private static readonly string[] Tables = ["commission_entry", "commission_rate"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "commission_entry",
                schema: "sales",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    salesperson_id = table.Column<Guid>(type: "uuid", nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    is_reversal = table.Column<bool>(type: "boolean", nullable: false),
                    percent = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission_entry", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_commission_entry_percent", "percent > 0 AND percent <= 100");
                    table.CheckConstraint("ck_commission_entry_sign", "amount = 0 OR sign(amount) = sign(base_amount)");
                    table.ForeignKey(
                        name: "fk_commission_entry_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "sales",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "commission_rate",
                schema: "sales",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    salesperson_id = table.Column<Guid>(type: "uuid", nullable: true),
                    percent = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_voided = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_commission_rate", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_commission_rate_percent", "percent BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_commission_rate_validity", "valid_to >= valid_from");
                });

            migrationBuilder.CreateIndex(
                name: "ix_commission_entry_date",
                schema: "sales",
                table: "commission_entry",
                columns: new[] { "tenant_id", "company_id", "date" })
                .Annotation("Npgsql:IndexInclude", new[] { "branch_id", "salesperson_id", "is_reversal", "base_amount", "amount" });

            migrationBuilder.CreateIndex(
                name: "ix_commission_entry_document",
                schema: "sales",
                table: "commission_entry",
                columns: new[] { "tenant_id", "document_id", "is_reversal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_commission_rate_timeline",
                schema: "sales",
                table: "commission_rate",
                columns: new[] { "tenant_id", "company_id", "salesperson_id", "valid_from" },
                unique: true,
                filter: "NOT is_voided")
                .Annotation("Npgsql:NullsDistinct", false);

            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantRowLevelSecurity("sales", table);
            }

            // El libro no se corrige: un movimiento se compensa con otro.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON sales.commission_entry
                  FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.DisableTenantRowLevelSecurity("sales", table);
                migrationBuilder.DropTable(name: table, schema: "sales");
            }
        }
    }
}
