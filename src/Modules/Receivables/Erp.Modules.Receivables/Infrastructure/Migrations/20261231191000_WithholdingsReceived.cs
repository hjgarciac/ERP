using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Receivables.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WithholdingsReceived : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "withholding_received",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    number = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    certificate_date = table.Column<DateOnly>(type: "date", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    voided_on = table.Column<DateOnly>(type: "date", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_received", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_withholding_received_amount", "amount > 0");
                    table.CheckConstraint("ck_withholding_received_voided", "(voided_at IS NULL) = (voided_on IS NULL) AND (voided_at IS NULL) = (voided_by IS NULL) AND (voided_at IS NULL) = (void_reason IS NULL)");
                    table.ForeignKey(
                        name: "fk_withholding_received_open_item_tenant_id_open_item_id",
                        columns: x => new { x.tenant_id, x.open_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_tenant_id_open_item_id",
                schema: "receivables",
                table: "withholding_received",
                columns: new[] { "tenant_id", "open_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_company_date",
                schema: "receivables",
                table: "withholding_received",
                columns: new[] { "tenant_id", "company_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_number",
                schema: "receivables",
                table: "withholding_received",
                columns: new[] { "tenant_id", "company_id", "party_id", "tax_code", "number" },
                unique: true,
                filter: "voided_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_voided",
                schema: "receivables",
                table: "withholding_received",
                columns: new[] { "tenant_id", "company_id", "voided_on" },
                filter: "voided_on IS NOT NULL");

            migrationBuilder.CreateTable(
                name: "withholding_received_line",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    withholding_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_withholding_received_line", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_withholding_received_line_amounts", "amount > 0 AND amount <= tax_base");
                    table.ForeignKey(
                        name: "fk_withholding_received_line_withholding",
                        columns: x => new { x.tenant_id, x.withholding_id },
                        principalSchema: "receivables",
                        principalTable: "withholding_received",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_withholding_received_line_open_item_tenant_id_open_item_id",
                        columns: x => new { x.tenant_id, x.open_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_line_tenant_id_open_item_id",
                schema: "receivables",
                table: "withholding_received_line",
                columns: new[] { "tenant_id", "open_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_withholding_received_line_number",
                schema: "receivables",
                table: "withholding_received_line",
                columns: new[] { "tenant_id", "withholding_id", "line_number" },
                unique: true);

            foreach (var table in new[] { "withholding_received", "withholding_received_line" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("receivables", table);
            }

            // Del comprobante solo cambia su anulación; un error se corrige anulándolo y registrando otro.
            migrationBuilder.Sql(
                """
                CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON receivables.withholding_received_line
                  FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER no_delete BEFORE DELETE ON receivables.withholding_received
                  FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER immutable BEFORE UPDATE ON receivables.withholding_received
                  FOR EACH ROW
                  WHEN (OLD.voided_at IS NOT NULL
                        OR (OLD.company_id, OLD.branch_id, OLD.party_id, OLD.tax_code, OLD.number, OLD.certificate_date, OLD.posting_date,
                            OLD.currency, OLD.amount, OLD.open_item_id)
                           IS DISTINCT FROM
                           (NEW.company_id, NEW.branch_id, NEW.party_id, NEW.tax_code, NEW.number, NEW.certificate_date, NEW.posting_date,
                            NEW.currency, NEW.amount, NEW.open_item_id))
                  EXECUTE FUNCTION audit.reject_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "withholding_received_line",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "withholding_received",
                schema: "receivables");
        }
    }
}
