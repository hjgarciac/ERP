using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiscalConnections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fiscal_connection",
                schema: "localization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    package = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    environment = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    contract = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    protected_secrets = table.Column<string>(type: "text", nullable: true),
                    tested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    test_error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    closed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fiscal_connection", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_fiscal_connection_contract", "contract IN ('default', 'own')");
                    table.CheckConstraint("ck_fiscal_connection_environment", "environment IN ('simulated', 'test', 'production')");
                    table.CheckConstraint("ck_fiscal_connection_status", "status IN ('draft', 'active', 'closed')");
                });

            migrationBuilder.CreateTable(
                name: "fiscal_submission",
                schema: "localization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    store = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    number = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    round = table.Column<int>(type: "integer", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    may_have_arrived = table.Column<bool>(type: "boolean", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    waits = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    in_contingency = table.Column<bool>(type: "boolean", nullable: false),
                    due_transition = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    due_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    tracking_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    unique_code = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    payload_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    payload = table.Column<byte[]>(type: "bytea", nullable: true),
                    messages = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    settled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fiscal_submission", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_fiscal_submission_status", "status IN ('queued', 'sending', 'uncertain', 'pending', 'accepted', 'rejected', 'failed', 'blocked', 'cancelled')");
                    table.ForeignKey(
                        name: "fk_fiscal_submission_fiscal_connection_tenant_id_connection_id",
                        columns: x => new { x.tenant_id, x.connection_id },
                        principalSchema: "localization",
                        principalTable: "fiscal_connection",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_connection_active",
                schema: "localization",
                table: "fiscal_connection",
                columns: new[] { "tenant_id", "company_id" },
                unique: true,
                filter: "status = 'active'");

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_connection_company",
                schema: "localization",
                table: "fiscal_connection",
                columns: new[] { "tenant_id", "company_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_submission_document",
                schema: "localization",
                table: "fiscal_submission",
                columns: new[] { "tenant_id", "document_id", "round" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_submission_due",
                schema: "localization",
                table: "fiscal_submission",
                columns: new[] { "tenant_id", "next_attempt_at", "id" },
                filter: "next_attempt_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_submission_tenant_id_connection_id",
                schema: "localization",
                table: "fiscal_submission",
                columns: new[] { "tenant_id", "connection_id" });

            foreach (var table in new[] { "fiscal_connection", "fiscal_submission" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("localization", table);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fiscal_submission",
                schema: "localization");

            migrationBuilder.DropTable(
                name: "fiscal_connection",
                schema: "localization");
        }
    }
}
