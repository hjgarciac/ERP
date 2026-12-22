using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProductWithholdingCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "withholding_category",
                schema: "catalog",
                table: "products",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "withholding_category",
                schema: "catalog",
                table: "products");
        }
    }
}
