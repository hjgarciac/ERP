using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Organization.Infrastructure.Migrations
{
    /// <summary>Formato opcional del número: periodo y ceros a la izquierda. Las series que ya existen siguen escribiendo prefijo y número.</summary>
    public partial class NumberingSeriesFormat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<short>(
                name: "number_period",
                schema: "organization",
                table: "numbering_series",
                type: "smallint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "number_digits",
                schema: "organization",
                table: "numbering_series",
                type: "integer",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_numbering_series_format",
                schema: "organization",
                table: "numbering_series",
                sql: "number_period IN (1, 2) AND number_digits BETWEEN 1 AND 15");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_numbering_series_format",
                schema: "organization",
                table: "numbering_series");

            migrationBuilder.DropColumn(
                name: "number_digits",
                schema: "organization",
                table: "numbering_series");

            migrationBuilder.DropColumn(
                name: "number_period",
                schema: "organization",
                table: "numbering_series");
        }
    }
}
