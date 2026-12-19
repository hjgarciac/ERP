using System;
using Erp.Documents.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.IntegrationTests.Documents.Migrations
{
    /// <inheritdoc />
    public partial class InitialDocumentsTest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "doc_test");

            migrationBuilder.CreateTable(
                name: "document",
                schema: "doc_test",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    branch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    point_of_sale = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    document_date = table.Column<DateOnly>(type: "date", nullable: true),
                    posting_date = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    series_id = table.Column<Guid>(type: "uuid", nullable: true),
                    number_prefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    number = table.Column<long>(type: "bigint", nullable: true),
                    number_text = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    numbering_rule_set_id = table.Column<Guid>(type: "uuid", nullable: true),
                    currency_code = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    base_currency_code = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    exchange_rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    exchange_rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    exchange_rate_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    exchange_rate_source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    exchange_rate_date = table.Column<DateOnly>(type: "date", nullable: true),
                    reference_currency_code = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: true),
                    reference_rate = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: true),
                    reference_rate_id = table.Column<Guid>(type: "uuid", nullable: true),
                    subtotal = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    net_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    withholding_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rounding_adjustment = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    payable_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    base_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    reference_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    rounding_scope = table.Column<short>(type: "smallint", nullable: false),
                    status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    fiscal_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    status_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    issued_by = table.Column<Guid>(type: "uuid", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    tax_rule_set_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tax_rule_set_version = table.Column<int>(type: "integer", nullable: true),
                    ext = table.Column<string>(type: "jsonb", nullable: false),
                    pdf_object_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    pdf_generated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_document_ext", "jsonb_typeof(ext) = 'object'");
                    table.CheckConstraint("ck_document_issued", "issued_at IS NOT NULL OR (voided_at IS NULL AND number IS NULL)");
                    table.CheckConstraint("ck_document_rate", "exchange_rate > 0 AND (reference_rate IS NULL OR reference_rate > 0)");
                });

            migrationBuilder.CreateTable(
                name: "document_line",
                schema: "doc_test",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<short>(type: "smallint", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: true),
                    variant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    price_includes_tax = table.Column<bool>(type: "boolean", nullable: false),
                    discount_percent = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    discount_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: true),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lot_number = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    gross_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    discount_total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    net_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    withholding_amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    total = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    ext = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_line", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_document_line_ext", "jsonb_typeof(ext) = 'object'");
                    table.CheckConstraint("ck_document_line_quantity", "quantity > 0 AND quantity_base > 0");
                    table.ForeignKey(
                        name: "fk_document_line_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "doc_test",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "document_tax",
                schema: "doc_test",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_withholding = table.Column<bool>(type: "boolean", nullable: false),
                    tax_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rule_set_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_tax", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_document_tax_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "doc_test",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "document_line_tax",
                schema: "doc_test",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_withholding = table.Column<bool>(type: "boolean", nullable: false),
                    tax_base = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rate = table.Column<decimal>(type: "numeric(9,6)", precision: 9, scale: 6, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    rule_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_line_tax", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_document_line_tax_document_line_tenant_id_line_id",
                        columns: x => new { x.tenant_id, x.line_id },
                        principalSchema: "doc_test",
                        principalTable: "document_line",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "document_link",
                schema: "doc_test",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    quantity_base = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_document_link", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_document_link_quantity", "quantity_base > 0");
                    table.ForeignKey(
                        name: "fk_document_link_document_line_tenant_id_line_id",
                        columns: x => new { x.tenant_id, x.line_id },
                        principalSchema: "doc_test",
                        principalTable: "document_line",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_document_link_document_line_tenant_id_source_line_id",
                        columns: x => new { x.tenant_id, x.source_line_id },
                        principalSchema: "doc_test",
                        principalTable: "document_line",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_document_link_document_tenant_id_document_id",
                        columns: x => new { x.tenant_id, x.document_id },
                        principalSchema: "doc_test",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_document_link_document_tenant_id_source_document_id",
                        columns: x => new { x.tenant_id, x.source_document_id },
                        principalSchema: "doc_test",
                        principalTable: "document",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_document_number",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "series_id", "number" },
                unique: true,
                filter: "number IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_document_party",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "party_id", "document_date" },
                filter: "party_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_document_pdf_pending",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "id" },
                filter: "issued_at IS NOT NULL AND pdf_object_key IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_document_rate",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "exchange_rate_id" },
                filter: "exchange_rate_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_document_type_date",
                schema: "doc_test",
                table: "document",
                columns: new[] { "tenant_id", "document_type", "company_id", "document_date" });

            migrationBuilder.CreateIndex(
                name: "ix_document_line_number",
                schema: "doc_test",
                table: "document_line",
                columns: new[] { "tenant_id", "document_id", "line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_document_line_product",
                schema: "doc_test",
                table: "document_line",
                columns: new[] { "tenant_id", "product_id" },
                filter: "product_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_document_line_tax_document",
                schema: "doc_test",
                table: "document_line_tax",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_line_tax_line",
                schema: "doc_test",
                table: "document_line_tax",
                columns: new[] { "tenant_id", "line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_link_document",
                schema: "doc_test",
                table: "document_link",
                columns: new[] { "tenant_id", "document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_link_line",
                schema: "doc_test",
                table: "document_link",
                columns: new[] { "tenant_id", "line_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_link_source",
                schema: "doc_test",
                table: "document_link",
                columns: new[] { "tenant_id", "source_document_id" });

            migrationBuilder.CreateIndex(
                name: "ix_document_link_source_line",
                schema: "doc_test",
                table: "document_link",
                columns: new[] { "tenant_id", "source_line_id", "kind" });

            migrationBuilder.CreateIndex(
                name: "ix_document_tax_document",
                schema: "doc_test",
                table: "document_tax",
                columns: new[] { "tenant_id", "document_id" });

            // RLS en las cinco tablas e inmutabilidad de los emitidos en la base (triggers del motor de documentos).
            migrationBuilder.AddDocumentGuards(schema: "doc_test");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropDocumentGuards(schema: "doc_test");

            migrationBuilder.DropTable(
                name: "document_line_tax",
                schema: "doc_test");

            migrationBuilder.DropTable(
                name: "document_link",
                schema: "doc_test");

            migrationBuilder.DropTable(
                name: "document_tax",
                schema: "doc_test");

            migrationBuilder.DropTable(
                name: "document_line",
                schema: "doc_test");

            migrationBuilder.DropTable(
                name: "document",
                schema: "doc_test");
        }
    }
}
