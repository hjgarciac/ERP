using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Localization.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FiscalSubmissionCompany : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_fiscal_submission_company",
                schema: "localization",
                table: "fiscal_submission",
                columns: new[] { "tenant_id", "company_id", "issued_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_fiscal_submission_company",
                schema: "localization",
                table: "fiscal_submission");
        }
    }
}
