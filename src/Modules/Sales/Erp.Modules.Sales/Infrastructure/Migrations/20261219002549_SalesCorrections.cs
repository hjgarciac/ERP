using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Sales.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SalesCorrections : Migration
    {
        private static readonly string[] PartTables = ["correction_reference", "return_line", "return_cost"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "correction_reference",
                schema: "sales",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correction_reference", x => new { x.tenant_id, x.document_id });
                    table.ForeignKey(
                        name: "fk_correction_reference_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "sales",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_correction_reference_document_tenant_id_invoice_id",
                        columns: x => new { x.tenant_id, x.invoice_id },
                        principalSchema: "sales",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "return_cost",
                schema: "sales",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lot_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    serial = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    disposition = table.Column<short>(type: "smallint", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit_cost = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    value = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_return_cost", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_return_cost_values", "quantity > 0 AND unit_cost >= 0 AND disposition IN (1, 2, 3)");
                    table.CheckConstraint("ck_return_cost_warehouse", "(disposition = 3) = (warehouse_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_return_cost_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "sales",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "return_line",
                schema: "sales",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    disposition = table.Column<short>(type: "smallint", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_return_line", x => new { x.tenant_id, x.line_id });
                    table.CheckConstraint("ck_return_line_disposition", "disposition IN (1, 2, 3, 4) AND (disposition IN (1, 2)) = (warehouse_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_return_line_document_line_tenant_id_line_id",
                        columns: x => new { x.tenant_id, x.line_id },
                        principalSchema: "sales",
                        principalTable: "document_line",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_return_line_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "sales",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_correction_reference_invoice",
                schema: "sales",
                table: "correction_reference",
                columns: new[] { "tenant_id", "invoice_id" });

            migrationBuilder.CreateIndex(
                name: "ix_return_cost_document",
                schema: "sales",
                table: "return_cost",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_return_cost_invoice_line",
                schema: "sales",
                table: "return_cost",
                columns: new[] { "tenant_id", "invoice_line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_return_line_tenant_id_document_id",
                schema: "sales",
                table: "return_line",
                columns: new[] { "tenant_id", "document_id" });

            // Parte del documento: RLS y el mismo trigger que sus líneas (inmutables una vez emitido).
            foreach (var table in PartTables)
            {
                migrationBuilder.EnableTenantRowLevelSecurity("sales", table);
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_immutable BEFORE INSERT OR UPDATE OR DELETE ON "sales".{table}
                      FOR EACH ROW EXECUTE FUNCTION "sales".document_part_guard();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in PartTables)
            {
                migrationBuilder.Sql($"""DROP TRIGGER IF EXISTS {table}_immutable ON "sales".{table};""");
            }

            migrationBuilder.DropTable(
                name: "correction_reference",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "return_cost",
                schema: "sales");

            migrationBuilder.DropTable(
                name: "return_line",
                schema: "sales");
        }
    }
}
