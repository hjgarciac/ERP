using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Catalog.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProductsUnitsAndPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Con SQL y no en el modelo: al guardar el snapshot, Npgsql pierde el esquema y ve cambios pendientes siempre.
            migrationBuilder.Sql(
                """
                CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;
                CREATE EXTENSION IF NOT EXISTS btree_gin WITH SCHEMA public;
                """);

            // Sin tildes ni mayúsculas. La usa la columna generada search_text: cambiarla exige regenerar la columna.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION catalog.fold(value text) RETURNS text
                LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE
                AS $$ SELECT lower(regexp_replace(normalize(value, NFD), '[\u0300-\u036F]', '', 'g')) $$;
                """);

            migrationBuilder.AddColumn<string>(
                name: "attributes",
                schema: "catalog",
                table: "products",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'");

            migrationBuilder.AddColumn<string>(
                name: "base_unit",
                schema: "catalog",
                table: "products",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "unit");

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                schema: "catalog",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "costing_method",
                schema: "catalog",
                table: "products",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "average");

            migrationBuilder.AddColumn<bool>(
                name: "is_active",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_weighable",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "parent_id",
                schema: "catalog",
                table: "products",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tax_category",
                schema: "catalog",
                table: "products",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "tracks_expiry",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "tracks_lots",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "tracks_serials",
                schema: "catalog",
                table: "products",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "type",
                schema: "catalog",
                table: "products",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "stockable");

            migrationBuilder.AddColumn<string>(
                name: "variant_key",
                schema: "catalog",
                table: "products",
                type: "character varying(205)",
                maxLength: 205,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "search_text",
                schema: "catalog",
                table: "products",
                type: "text",
                nullable: false,
                computedColumnSql: "catalog.fold(sku || ' ' || name)",
                stored: true);

            migrationBuilder.CreateTable(
                name: "price_list",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    prices_include_tax = table.Column<bool>(type: "boolean", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: true),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_list", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_price_list_default", "is_active OR NOT is_default");
                    table.CheckConstraint("ck_price_list_validity", "valid_to >= valid_from");
                });

            migrationBuilder.CreateTable(
                name: "product_barcode",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_barcode", x => new { x.tenant_id, x.id });
                    table.ForeignKey(
                        name: "fk_product_barcode_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "product_category",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_category", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "product_kit_component",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    component_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_kit_component", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_product_kit_component_quantity", "quantity > 0");
                    table.CheckConstraint("ck_product_kit_component_self", "kit_id <> component_id");
                    table.ForeignKey(
                        name: "fk_product_kit_component_products_tenant_id_component_id",
                        columns: x => new { x.tenant_id, x.component_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_product_kit_component_products_tenant_id_kit_id",
                        columns: x => new { x.tenant_id, x.kit_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "product_uom",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    factor = table.Column<decimal>(type: "numeric(19,10)", precision: 19, scale: 10, nullable: false),
                    for_purchase = table.Column<bool>(type: "boolean", nullable: false),
                    for_sale = table.Column<bool>(type: "boolean", nullable: false),
                    for_stock = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_uom", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_product_uom_factor", "factor > 0");
                    table.CheckConstraint("ck_product_uom_use", "for_purchase OR for_sale OR for_stock");
                    table.ForeignKey(
                        name: "fk_product_uom_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "uom",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    factor = table.Column<decimal>(type: "numeric(19,10)", precision: 19, scale: 10, nullable: true),
                    decimals = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_uom", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_uom_category", "category IN ('unit', 'weight', 'volume', 'length')");
                    table.CheckConstraint("ck_uom_decimals", "decimals BETWEEN 0 AND 6");
                    table.CheckConstraint("ck_uom_factor", "factor > 0");
                });

            migrationBuilder.CreateTable(
                name: "price_list_item",
                schema: "catalog",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    price_list_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uom = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    min_quantity = table.Column<decimal>(type: "numeric(19,6)", precision: 19, scale: 6, nullable: false),
                    price = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    is_voided = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_price_list_item", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_price_list_item_amounts", "price >= 0 AND min_quantity >= 0");
                    table.CheckConstraint("ck_price_list_item_validity", "valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_price_list_item_price_list_tenant_id_price_list_id",
                        columns: x => new { x.tenant_id, x.price_list_id },
                        principalSchema: "catalog",
                        principalTable: "price_list",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_price_list_item_products_tenant_id_product_id",
                        columns: x => new { x.tenant_id, x.product_id },
                        principalSchema: "catalog",
                        principalTable: "products",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_products_category",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "category_id" });

            migrationBuilder.CreateIndex(
                name: "ix_products_name",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_products_search",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "search_text" })
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "uuid_ops", "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_products_variant",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "parent_id", "variant_key" },
                unique: true,
                filter: "parent_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_costing_method",
                schema: "catalog",
                table: "products",
                sql: "costing_method IN ('average', 'fifo')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_expiry",
                schema: "catalog",
                table: "products",
                sql: "tracks_lots OR NOT tracks_expiry");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_tracking",
                schema: "catalog",
                table: "products",
                sql: "type = 'stockable' OR NOT (tracks_lots OR tracks_serials OR tracks_expiry OR is_weighable)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_type",
                schema: "catalog",
                table: "products",
                sql: "type IN ('stockable', 'service', 'kit')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_products_variant",
                schema: "catalog",
                table: "products",
                sql: "(parent_id IS NULL) = (variant_key IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_price_list_default",
                schema: "catalog",
                table: "price_list",
                columns: new[] { "tenant_id", "currency" },
                unique: true,
                filter: "is_default");

            migrationBuilder.CreateIndex(
                name: "ix_price_list_name",
                schema: "catalog",
                table: "price_list",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_price_list_item_tenant_id_price_list_id",
                schema: "catalog",
                table: "price_list_item",
                columns: new[] { "tenant_id", "price_list_id" });

            migrationBuilder.CreateIndex(
                name: "ix_price_list_item_timeline",
                schema: "catalog",
                table: "price_list_item",
                columns: new[] { "tenant_id", "product_id", "price_list_id", "uom", "min_quantity", "valid_from" },
                unique: true,
                filter: "NOT is_voided");

            migrationBuilder.CreateIndex(
                name: "ix_product_barcode_code",
                schema: "catalog",
                table: "product_barcode",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_barcode_tenant_id_product_id",
                schema: "catalog",
                table: "product_barcode",
                columns: new[] { "tenant_id", "product_id" });

            migrationBuilder.CreateIndex(
                name: "ix_product_category_name",
                schema: "catalog",
                table: "product_category",
                columns: new[] { "tenant_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_kit_component_kit",
                schema: "catalog",
                table: "product_kit_component",
                columns: new[] { "tenant_id", "kit_id", "component_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_kit_component_tenant_id_component_id",
                schema: "catalog",
                table: "product_kit_component",
                columns: new[] { "tenant_id", "component_id" });

            migrationBuilder.CreateIndex(
                name: "ix_product_uom_product",
                schema: "catalog",
                table: "product_uom",
                columns: new[] { "tenant_id", "product_id", "uom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_uom_code",
                schema: "catalog",
                table: "uom",
                columns: new[] { "tenant_id", "code" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_products_product_category_tenant_id_category_id",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "category_id" },
                principalSchema: "catalog",
                principalTable: "product_category",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_products_products_tenant_id_parent_id",
                schema: "catalog",
                table: "products",
                columns: new[] { "tenant_id", "parent_id" },
                principalSchema: "catalog",
                principalTable: "products",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            foreach (var table in new[]
            {
                "product_category", "uom", "product_uom", "product_barcode", "product_kit_component", "price_list", "price_list_item",
            })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("catalog", table);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_products_product_category_tenant_id_category_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropForeignKey(
                name: "fk_products_products_tenant_id_parent_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropTable(
                name: "price_list_item",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "product_barcode",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "product_category",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "product_kit_component",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "product_uom",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "uom",
                schema: "catalog");

            migrationBuilder.DropTable(
                name: "price_list",
                schema: "catalog");

            migrationBuilder.DropIndex(
                name: "ix_products_category",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropIndex(
                name: "ix_products_name",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropIndex(
                name: "ix_products_search",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropIndex(
                name: "ix_products_variant",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_costing_method",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_expiry",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_tracking",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_type",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropCheckConstraint(
                name: "ck_products_variant",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "search_text",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "attributes",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "base_unit",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "category_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "costing_method",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "is_active",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "is_weighable",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "parent_id",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "tax_category",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "tracks_expiry",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "tracks_lots",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "tracks_serials",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "type",
                schema: "catalog",
                table: "products");

            migrationBuilder.DropColumn(
                name: "variant_key",
                schema: "catalog",
                table: "products");

            migrationBuilder.Sql("DROP FUNCTION catalog.fold(text);");
        }
    }
}
