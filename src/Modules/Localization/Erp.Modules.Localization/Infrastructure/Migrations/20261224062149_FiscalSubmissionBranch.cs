using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiscalSubmissionBranch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "branch_id",
                schema: "localization",
                table: "fiscal_submission",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_fiscal_submission_branch",
                schema: "localization",
                table: "fiscal_submission",
                columns: new[] { "tenant_id", "branch_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_fiscal_submission_branch",
                schema: "localization",
                table: "fiscal_submission");

            migrationBuilder.DropColumn(
                name: "branch_id",
                schema: "localization",
                table: "fiscal_submission");
        }
    }
}
