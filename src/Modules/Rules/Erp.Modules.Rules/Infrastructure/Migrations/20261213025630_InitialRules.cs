using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Rules.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "rules");

            migrationBuilder.CreateTable(
                name: "rule_set",
                schema: "rules",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    definition_key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    published_by = table.Column<Guid>(type: "uuid", nullable: true),
                    publish_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    frozen_units = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule_set", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rule_set_publication", "num_nonnulls(published_at, published_by, publish_reason, frozen_units) = CASE WHEN status = 'published' THEN 4 ELSE 0 END");
                    table.CheckConstraint("ck_rule_set_status", "status IN ('draft', 'published')");
                    table.CheckConstraint("ck_rule_set_version", "version > 0");
                });

            migrationBuilder.CreateTable(
                name: "value_unit",
                schema: "rules",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    value = table.Column<decimal>(type: "numeric(24,8)", precision: 24, scale: 8, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_value_unit", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_value_unit_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.CheckConstraint("ck_value_unit_value", "value > 0");
                });

            migrationBuilder.CreateTable(
                name: "rule",
                schema: "rules",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    rule_set_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    combination = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    condition = table.Column<string>(type: "jsonb", nullable: true),
                    outcome = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rule", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_rule_combination", "combination IN ('cumulative', 'exclusive')");
                    table.CheckConstraint("ck_rule_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_rule_rule_set_tenant_id_rule_set_id",
                        columns: x => new { x.tenant_id, x.rule_set_id },
                        principalSchema: "rules",
                        principalTable: "rule_set",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_rule_code",
                schema: "rules",
                table: "rule",
                columns: new[] { "tenant_id", "rule_set_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rule_set_draft",
                schema: "rules",
                table: "rule_set",
                columns: new[] { "tenant_id", "code" },
                unique: true,
                filter: "status = 'draft'");

            migrationBuilder.CreateIndex(
                name: "ix_rule_set_version",
                schema: "rules",
                table: "rule_set",
                columns: new[] { "tenant_id", "code", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_value_unit_start",
                schema: "rules",
                table: "value_unit",
                columns: new[] { "tenant_id", "code", "valid_from" },
                unique: true);

            foreach (var table in new[] { "rule_set", "rule", "value_unit" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("rules", table);
            }

            // Una versión publicada no cambia, tampoco con SQL directo: hay documentos calculados con ella.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION rules.protect_published_rule_set() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path = pg_catalog, pg_temp
                AS $function$
                BEGIN
                    IF OLD.status = 'published' THEN
                        RAISE EXCEPTION 'La versión % de % está publicada y no se puede cambiar', OLD.version, OLD.code
                            USING ERRCODE = 'restrict_violation';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END
                $function$;
                CREATE TRIGGER protect_published BEFORE UPDATE OR DELETE ON rules.rule_set
                    FOR EACH ROW EXECUTE FUNCTION rules.protect_published_rule_set();

                CREATE FUNCTION rules.protect_published_rule() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path = pg_catalog, pg_temp
                AS $function$
                BEGIN
                    -- Al descartar un borrador sus reglas se borran en cascada cuando él ya no existe: no hay nada que proteger.
                    IF EXISTS (
                        SELECT 1 FROM rules.rule_set s
                         WHERE s.status = 'published'
                           AND ((TG_OP <> 'INSERT' AND s.tenant_id = OLD.tenant_id AND s.id = OLD.rule_set_id)
                             OR (TG_OP <> 'DELETE' AND s.tenant_id = NEW.tenant_id AND s.id = NEW.rule_set_id)))
                    THEN
                        RAISE EXCEPTION 'La regla es de una versión publicada y no se puede cambiar'
                            USING ERRCODE = 'restrict_violation';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END
                $function$;
                CREATE TRIGGER protect_published BEFORE INSERT OR UPDATE OR DELETE ON rules.rule
                    FOR EACH ROW EXECUTE FUNCTION rules.protect_published_rule();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rule",
                schema: "rules");

            migrationBuilder.DropTable(
                name: "value_unit",
                schema: "rules");

            migrationBuilder.DropTable(
                name: "rule_set",
                schema: "rules");

            migrationBuilder.Sql("DROP FUNCTION rules.protect_published_rule(); DROP FUNCTION rules.protect_published_rule_set();");
        }
    }
}
