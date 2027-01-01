using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Purchasing.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WithholdingCertificates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "control_number",
                schema: "purchasing",
                table: "supplier_reference",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "withholding_certificate",
                schema: "purchasing",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_certificate", x => new { x.tenant_id, x.document_id });
                    table.ForeignKey(
                        name: "fk_withholding_certificate_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "purchasing",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "withholding_certificate_line",
                schema: "purchasing",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    source_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    source_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    control_number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    source_date = table.Column<DateOnly>(type: "date", nullable: false),
                    source_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    source_net = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    withheld = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    taxes = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_certificate_line", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_withholding_certificate_line_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "purchasing",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_withholding_certificate_line_source",
                        columns: x => new { x.tenant_id, x.source_document_id },
                        principalSchema: "purchasing",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_certificate_line_number",
                schema: "purchasing",
                table: "withholding_certificate_line",
                columns: new[] { "tenant_id", "document_id", "line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_withholding_certificate_line_source",
                schema: "purchasing",
                table: "withholding_certificate_line",
                columns: new[] { "tenant_id", "source_document_id", "tax_code" });

            // Son parte del documento: RLS y el mismo trigger que sus líneas.
            foreach (var table in new[] { "withholding_certificate", "withholding_certificate_line" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("purchasing", table);
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_immutable BEFORE INSERT OR UPDATE OR DELETE ON "purchasing".{table}
                      FOR EACH ROW EXECUTE FUNCTION "purchasing".document_part_guard();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "withholding_certificate_line",
                schema: "purchasing");

            migrationBuilder.DropTable(
                name: "withholding_certificate",
                schema: "purchasing");

            migrationBuilder.DropColumn(
                name: "control_number",
                schema: "purchasing",
                table: "supplier_reference");
        }
    }
}
