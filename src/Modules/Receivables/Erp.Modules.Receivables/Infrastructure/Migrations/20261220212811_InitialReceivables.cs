using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Receivables.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialReceivables : Migration
    {
        private static readonly string[] AllTables =
        [
            "open_item", "item_installment", "payment", "payment_line", "payment_tax", "allocation", "revaluation", "revaluation_line",
            "export_layout",
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "receivables");

            migrationBuilder.CreateTable(
                name: "export_layout",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    delimiter = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    date_format = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    decimal_separator = table.Column<string>(type: "character varying(1)", maxLength: 1, nullable: false),
                    include_header = table.Column<bool>(type: "boolean", nullable: false),
                    columns = table.Column<string>(type: "jsonb", nullable: false),
                    accounts = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_export_layout", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_export_layout_separators", "decimal_separator IN ('.', ',')");
                });

            migrationBuilder.CreateTable(
                name: "open_item",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<short>(type: "smallint", nullable: false),
                    nature = table.Column<short>(type: "smallint", nullable: false),
                    source_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    applied = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_applied = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    indexed = table.Column<bool>(type: "boolean", nullable: false),
                    document_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_open_item", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_open_item_amounts", "amount > 0 AND applied >= 0 AND applied <= amount AND side IN (1, 2) AND nature IN (1, 2)");
                });

            migrationBuilder.CreateTable(
                name: "revaluation",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_reversal = table.Column<bool>(type: "boolean", nullable: false),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reverses_id = table.Column<Guid>(type: "uuid", nullable: true),
                    base_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    difference = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_revaluation", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "allocation",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<short>(type: "smallint", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    charge_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    applied_on = table.Column<DateOnly>(type: "date", nullable: false),
                    charge_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    charge_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    credit_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    fx_difference = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    automatic = table.Column<bool>(type: "boolean", nullable: false),
                    reversed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    reversed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reversed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    reversal_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allocation", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_allocation_amounts", "charge_amount > 0 AND credit_amount > 0 AND charge_item_id <> credit_item_id");
                    table.ForeignKey(
                        name: "fk_allocation_open_item_tenant_id_charge_item_id",
                        columns: x => new { x.tenant_id, x.charge_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_allocation_open_item_tenant_id_credit_item_id",
                        columns: x => new { x.tenant_id, x.credit_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "item_installment",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_installment", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_item_installment_amount", "amount >= 0 AND number >= 1");
                    table.ForeignKey(
                        name: "fk_item_installment_open_item_tenant_id_open_item_id",
                        columns: x => new { x.tenant_id, x.open_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payment",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    series_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<long>(type: "bigint", nullable: false),
                    number_text = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_rule_set_id = table.Column<Guid>(type: "uuid", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_payment_amounts", "amount > 0 AND rate > 0 AND kind IN (1, 2)");
                    table.ForeignKey(
                        name: "fk_payment_open_item_tenant_id_open_item_id",
                        columns: x => new { x.tenant_id, x.open_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "revaluation_line",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    revaluation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    open_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<short>(type: "smallint", nullable: false),
                    nature = table.Column<short>(type: "smallint", nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    balance = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    carried_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    revalued_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    difference = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_revaluation_line", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_revaluation_line_open_item_tenant_id_open_item_id",
                        columns: x => new { x.tenant_id, x.open_item_id },
                        principalSchema: "receivables",
                        principalTable: "open_item",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_revaluation_line_revaluation_tenant_id_revaluation_id",
                        columns: x => new { x.tenant_id, x.revaluation_id },
                        principalSchema: "receivables",
                        principalTable: "revaluation",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_line",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    method = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    currency = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    payment_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_line", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_payment_line_amounts", "amount > 0 AND rate > 0");
                    table.ForeignKey(
                        name: "fk_payment_line_payment_tenant_id_payment_id",
                        columns: x => new { x.tenant_id, x.payment_id },
                        principalSchema: "receivables",
                        principalTable: "payment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_tax",
                schema: "receivables",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    rule_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    tax_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_tax", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_payment_tax_payment_tenant_id_payment_id",
                        columns: x => new { x.tenant_id, x.payment_id },
                        principalSchema: "receivables",
                        principalTable: "payment",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_allocation_charge",
                schema: "receivables",
                table: "allocation",
                columns: new[] { "tenant_id", "charge_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_allocation_company_date",
                schema: "receivables",
                table: "allocation",
                columns: new[] { "tenant_id", "company_id", "applied_on" });

            migrationBuilder.CreateIndex(
                name: "ix_allocation_credit",
                schema: "receivables",
                table: "allocation",
                columns: new[] { "tenant_id", "credit_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_allocation_payment",
                schema: "receivables",
                table: "allocation",
                columns: new[] { "tenant_id", "payment_id" },
                filter: "payment_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_allocation_reversed",
                schema: "receivables",
                table: "allocation",
                columns: new[] { "tenant_id", "company_id", "reversed_on" },
                filter: "reversed_on IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_export_layout_code",
                schema: "receivables",
                table: "export_layout",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_item_installment_item",
                schema: "receivables",
                table: "item_installment",
                columns: new[] { "tenant_id", "open_item_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_open_item_open",
                schema: "receivables",
                table: "open_item",
                columns: new[] { "tenant_id", "company_id", "side", "currency" },
                filter: "cancelled_at IS NULL AND applied < amount");

            migrationBuilder.CreateIndex(
                name: "ix_open_item_party",
                schema: "receivables",
                table: "open_item",
                columns: new[] { "tenant_id", "party_id", "side", "due_date" });

            migrationBuilder.CreateIndex(
                name: "ix_open_item_source",
                schema: "receivables",
                table: "open_item",
                columns: new[] { "tenant_id", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_company_date",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "company_id", "payment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_number",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "series_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_party",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "party_id", "payment_date" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_tenant_id_open_item_id",
                schema: "receivables",
                table: "payment",
                columns: new[] { "tenant_id", "open_item_id" });

            migrationBuilder.CreateIndex(
                name: "ix_payment_line_payment",
                schema: "receivables",
                table: "payment_line",
                columns: new[] { "tenant_id", "payment_id", "line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_tax_payment",
                schema: "receivables",
                table: "payment_tax",
                columns: new[] { "tenant_id", "payment_id" });

            migrationBuilder.CreateIndex(
                name: "ix_revaluation_closing",
                schema: "receivables",
                table: "revaluation",
                columns: new[] { "tenant_id", "company_id", "posting_date" },
                unique: true,
                filter: "NOT is_reversal");

            migrationBuilder.CreateIndex(
                name: "ix_revaluation_reverses",
                schema: "receivables",
                table: "revaluation",
                columns: new[] { "tenant_id", "reverses_id" },
                unique: true,
                filter: "reverses_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_revaluation_line_revaluation",
                schema: "receivables",
                table: "revaluation_line",
                columns: new[] { "tenant_id", "revaluation_id" });

            migrationBuilder.CreateIndex(
                name: "ix_revaluation_line_tenant_id_open_item_id",
                schema: "receivables",
                table: "revaluation_line",
                columns: new[] { "tenant_id", "open_item_id" });

            foreach (var table in AllTables)
            {
                migrationBuilder.EnableTenantRowLevelSecurity("receivables", table);
            }

            // Recibos, vencimientos y revaluaciones no se corrigen: se compensan con otro movimiento (desaplicar, reverso).
            foreach (var table in ReceivablesDbContext.InsertOnlyTables)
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
            foreach (var table in ReceivablesDbContext.InsertOnlyTables)
            {
                migrationBuilder.Sql($"DROP TRIGGER IF EXISTS insert_only ON receivables.{table};");
            }

            foreach (var table in AllTables)
            {
                migrationBuilder.DisableTenantRowLevelSecurity("receivables", table);
            }

            migrationBuilder.DropTable(
                name: "allocation",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "export_layout",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "item_installment",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "payment_line",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "payment_tax",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "revaluation_line",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "payment",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "revaluation",
                schema: "receivables");

            migrationBuilder.DropTable(
                name: "open_item",
                schema: "receivables");
        }
    }
}
