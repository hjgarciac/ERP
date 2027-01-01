using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Rules.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LinkedValueUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "rate_currency",
                schema: "rules",
                table: "value_unit",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "rate_type",
                schema: "rules",
                table: "value_unit",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_value_unit_rate",
                schema: "rules",
                table: "value_unit",
                sql: "(rate_currency IS NULL) = (rate_type IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_value_unit_rate",
                schema: "rules",
                table: "value_unit");

            migrationBuilder.DropColumn(
                name: "rate_currency",
                schema: "rules",
                table: "value_unit");

            migrationBuilder.DropColumn(
                name: "rate_type",
                schema: "rules",
                table: "value_unit");
        }
    }
}
