using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiscalDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "qr_content",
                schema: "localization",
                table: "fiscal_submission",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "receipt",
                schema: "localization",
                table: "fiscal_submission",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "receipt_type",
                schema: "localization",
                table: "fiscal_submission",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "fiscal_delivery",
                schema: "localization",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    recipient = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    due_transition = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fiscal_delivery", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_fiscal_delivery_status", "status IN ('queued', 'sent', 'no_recipient', 'failed', 'not_required')");
                    table.ForeignKey(
                        name: "fk_fiscal_delivery_fiscal_submission_tenant_id_submission_id",
                        columns: x => new { x.tenant_id, x.submission_id },
                        principalSchema: "localization",
                        principalTable: "fiscal_submission",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_delivery_document",
                schema: "localization",
                table: "fiscal_delivery",
                columns: new[] { "tenant_id", "document_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_delivery_due",
                schema: "localization",
                table: "fiscal_delivery",
                columns: new[] { "tenant_id", "next_attempt_at", "id" },
                filter: "next_attempt_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_delivery_tenant_id_submission_id",
                schema: "localization",
                table: "fiscal_delivery",
                columns: new[] { "tenant_id", "submission_id" });

            migrationBuilder.EnableTenantRowLevelSecurity("localization", "fiscal_delivery");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fiscal_delivery",
                schema: "localization");

            migrationBuilder.DropColumn(
                name: "qr_content",
                schema: "localization",
                table: "fiscal_submission");

            migrationBuilder.DropColumn(
                name: "receipt",
                schema: "localization",
                table: "fiscal_submission");

            migrationBuilder.DropColumn(
                name: "receipt_type",
                schema: "localization",
                table: "fiscal_submission");
        }
    }
}
