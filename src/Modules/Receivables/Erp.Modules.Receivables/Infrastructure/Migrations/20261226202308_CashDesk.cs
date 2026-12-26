using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Receivables.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CashDesk : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cash_session_id",
                schema: "receivables",
                table: "payment",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cash_register",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_register", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "cash_session",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    register_id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    cashier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    opened_on = table.Column<DateOnly>(type: "date", nullable: false),
                    opened_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    closing_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    needs_review = table.Column<bool>(type: "boolean", nullable: false),
                    reviewed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    review_note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_session", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cash_session_closed", "(closed_at IS NULL) = (closed_on IS NULL) AND (closed_at IS NULL OR closed_at >= opened_at)");
                    table.CheckConstraint("ck_cash_session_review", "(reviewed_at IS NULL AND reviewed_by IS NULL) OR (closed_at IS NOT NULL AND needs_review AND reviewed_at IS NOT NULL AND reviewed_by IS NOT NULL AND reviewed_by <> cashier_id)");
                    table.ForeignKey(
                        name: "fk_cash_session_cash_register_tenant_id_register_id",
                        columns: x => new { x.tenant_id, x.register_id },
                        principalSchema: "receivables",
                        principalTable: "cash_register",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_count",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    expected = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    counted = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    difference = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    difference_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_count", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cash_count_amounts", "counted >= 0 AND difference = counted - expected");
                    table.ForeignKey(
                        name: "fk_cash_count_cash_session_tenant_id_session_id",
                        columns: x => new { x.tenant_id, x.session_id },
                        principalSchema: "receivables",
                        principalTable: "cash_session",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cash_movement",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    concept = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cash_movement", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_cash_movement_amount", "amount > 0 AND kind IN (1, 2, 3)");
                    table.ForeignKey(
                        name: "fk_cash_movement_cash_session_tenant_id_session_id",
                        columns: x => new { x.tenant_id, x.session_id },
                        principalSchema: "receivables",
                        principalTable: "cash_session",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_cash_session",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "cash_session_id" },
                filter: "cash_session_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cash_count_session",
                schema: "receivables",
                table: "cash_count",
                columns: new[] { "tenant_id", "session_id", "currency" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cash_movement_date",
                schema: "receivables",
                table: "cash_movement",
                columns: new[] { "tenant_id", "posting_date" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_movement_session",
                schema: "receivables",
                table: "cash_movement",
                columns: new[] { "tenant_id", "session_id" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_register_code",
                schema: "receivables",
                table: "cash_register",
                columns: new[] { "tenant_id", "branch_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_branch",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "branch_id", "opened_on" });

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_closed",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "company_id", "closed_on" },
                filter: "closed_on IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_open_cashier",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "cashier_id" },
                unique: true,
                filter: "closed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_open_register",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "register_id" },
                unique: true,
                filter: "closed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_pending",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "branch_id" },
                filter: "needs_review AND reviewed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_cash_session_register",
                schema: "receivables",
                table: "cash_session",
                columns: new[] { "tenant_id", "register_id", "opened_on" });

            migrationBuilder.AddForeignKey(
                name: "fk_payment_cash_session_tenant_id_cash_session_id",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "cash_session_id" },
                principalSchema: "receivables",
                principalTable: "cash_session",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            foreach (var table in new[] { "cash_register", "cash_session", "cash_movement", "cash_count" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("receivables", table);
            }

            // Un movimiento de efectivo no se corrige: se compensa con el contrario. Lo contado tampoco: la revisión deja su conclusión aparte.
            foreach (var table in new[] { "cash_movement", "cash_count" })
            {
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON receivables.{table}
                      FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_payment_cash_session_tenant_id_cash_session_id",
                schema: "receivables",
                table: "payment");

            migrationBuilder.DropTable(
                name: "cash_count",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "cash_movement",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "cash_session",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "cash_register",
                schema: "receivables");

            migrationBuilder.DropIndex(
                name: "ix_payment_cash_session",
                schema: "receivables",
                table: "payment");

            migrationBuilder.DropColumn(
                name: "cash_session_id",
                schema: "receivables",
                table: "payment");
        }
    }
}
