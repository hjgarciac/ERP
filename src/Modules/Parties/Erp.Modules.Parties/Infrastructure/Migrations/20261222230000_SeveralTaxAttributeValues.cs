using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Parties.Infrastructure.Migrations
{
    /// <summary>
    /// Un atributo fiscal puede admitir varios valores a la vez: el índice único incluye el valor. Solo relaja la restricción (expand).
    /// </summary>
    public partial class SeveralTaxAttributeValues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_party_tax_attribute_timeline",
                schema: "parties",
                table: "party_tax_attribute");

            migrationBuilder.CreateIndex(
                name: "ix_party_tax_attribute_timeline",
                schema: "parties",
                table: "party_tax_attribute",
                columns: new[] { "tenant_id", "party_id", "key", "valid_from", "value" },
                unique: true,
                filter: "NOT is_voided");
        }

        /// <inheritdoc />
        /// <remarks>Falla si algún tercero ya tiene dos valores que empiezan el mismo día.</remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_party_tax_attribute_timeline",
                schema: "parties",
                table: "party_tax_attribute");

            migrationBuilder.CreateIndex(
                name: "ix_party_tax_attribute_timeline",
                schema: "parties",
                table: "party_tax_attribute",
                columns: new[] { "tenant_id", "party_id", "key", "valid_from" },
                unique: true,
                filter: "NOT is_voided");
        }
    }
}
