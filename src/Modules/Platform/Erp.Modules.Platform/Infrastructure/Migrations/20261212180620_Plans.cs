using System;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.Modules.Platform.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Plans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "feature_flag",
                schema: "platform",
                columns: table => new
                {
                    flag = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    percentage = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feature_flag", x => x.flag);
                    table.CheckConstraint("ck_feature_flag_percentage", "percentage BETWEEN 0 AND 100");
                });

            migrationBuilder.CreateTable(
                name: "module",
                schema: "platform",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    is_core = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_module", x => x.code);
                });

            migrationBuilder.CreateTable(
                name: "plan",
                schema: "platform",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    max_companies = table.Column<int>(type: "integer", nullable: true),
                    max_branches = table.Column<int>(type: "integer", nullable: true),
                    included_fiscal_documents = table.Column<long>(type: "bigint", nullable: true),
                    included_users = table.Column<long>(type: "bigint", nullable: true),
                    included_storage_bytes = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan", x => x.id);
                    table.CheckConstraint("ck_plan_limits", "least(max_companies, max_branches, included_fiscal_documents, included_users, included_storage_bytes) >= 0");
                });

            migrationBuilder.CreateTable(
                name: "tenant_feature_flag",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flag = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_feature_flag", x => new { x.tenant_id, x.flag });
                    table.ForeignKey(
                        name: "fk_tenant_feature_flag_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "add_on",
                schema: "platform",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    module_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    extra_branches = table.Column<int>(type: "integer", nullable: false),
                    extra_fiscal_documents = table.Column<long>(type: "bigint", nullable: false),
                    extra_users = table.Column<long>(type: "bigint", nullable: false),
                    extra_storage_bytes = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_add_on", x => x.code);
                    table.ForeignKey(
                        name: "fk_add_on_module_module_code",
                        column: x => x.module_code,
                        principalSchema: "platform",
                        principalTable: "module",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "feature",
                schema: "platform",
                columns: table => new
                {
                    code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    module_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    name_key = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feature", x => x.code);
                    table.ForeignKey(
                        name: "fk_feature_module_module_code",
                        column: x => x.module_code,
                        principalSchema: "platform",
                        principalTable: "module",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "plan_module",
                schema: "platform",
                columns: table => new
                {
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan_module", x => new { x.plan_id, x.module_code });
                    table.ForeignKey(
                        name: "fk_plan_module_module_module_code",
                        column: x => x.module_code,
                        principalSchema: "platform",
                        principalTable: "module",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_plan_module_plan_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "platform",
                        principalTable: "plan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tenant_subscription",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_subscription", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_tenant_subscription_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_tenant_subscription_plan_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "platform",
                        principalTable: "plan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tenant_subscription_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tenant_add_on",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    add_on_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_add_on", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_tenant_add_on_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.ForeignKey(
                        name: "fk_tenant_add_on_add_on_add_on_code",
                        column: x => x.add_on_code,
                        principalSchema: "platform",
                        principalTable: "add_on",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tenant_add_on_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "plan_feature",
                schema: "platform",
                columns: table => new
                {
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    feature_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plan_feature", x => new { x.plan_id, x.feature_code });
                    table.ForeignKey(
                        name: "fk_plan_feature_feature_feature_code",
                        column: x => x.feature_code,
                        principalSchema: "platform",
                        principalTable: "feature",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_plan_feature_plan_plan_id",
                        column: x => x.plan_id,
                        principalSchema: "platform",
                        principalTable: "plan",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tenant_entitlement_exception",
                schema: "platform",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    module_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    feature_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_to = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_entitlement_exception", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_tenant_entitlement_exception_period", "valid_to IS NULL OR valid_to >= valid_from");
                    table.CheckConstraint("ck_tenant_entitlement_exception_target", "num_nonnulls(module_code, feature_code) = 1");
                    table.ForeignKey(
                        name: "fk_tenant_entitlement_exception_feature_feature_code",
                        column: x => x.feature_code,
                        principalSchema: "platform",
                        principalTable: "feature",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tenant_entitlement_exception_module_module_code",
                        column: x => x.module_code,
                        principalSchema: "platform",
                        principalTable: "module",
                        principalColumn: "code",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tenant_entitlement_exception_tenant_tenant_id",
                        column: x => x.tenant_id,
                        principalSchema: "platform",
                        principalTable: "tenant",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_tenant_name_id",
                schema: "platform",
                table: "tenant",
                columns: new[] { "name", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_plan_code",
                schema: "platform",
                table: "plan",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_tenant_subscription_open",
                schema: "platform",
                table: "tenant_subscription",
                column: "tenant_id",
                unique: true,
                filter: "valid_to IS NULL");

            // Escrito a mano: catálogo de planes (sección 9 del plan de producto). Cambiarlo es otra migración.
            // TODO-COMERCIAL: empresas, sucursales y almacenamiento no están definidos; son valores de ejemplo.
            migrationBuilder.Sql(
                """
                INSERT INTO platform.module (code, name_key, is_core, sort_order, created_at, created_by)
                SELECT code, 'plans.modules.' || code, is_core, sort_order, now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('platform', true, 1), ('identity', true, 2), ('parties', false, 3), ('catalog', false, 4),
                    ('inventory', false, 5), ('sales', false, 6), ('purchasing', false, 7), ('receivables', false, 8),
                    ('currencies', false, 9), ('taxes', false, 10), ('reports', false, 11), ('accounting', false, 12),
                    ('integrations', false, 13), ('pos', false, 14)) AS m (code, is_core, sort_order);

                INSERT INTO platform.feature (code, module_code, name_key, created_at, created_by)
                SELECT code, module_code, 'plans.features.' || code, now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('e_invoicing', 'sales'), ('multi_warehouse', 'inventory'), ('multi_currency', 'currencies'),
                    ('lots_serials', 'inventory'), ('transit_transfers', 'inventory'), ('approvals', 'platform'),
                    ('public_api', 'integrations'), ('journal_entries', 'accounting'), ('dedicated_database', 'platform'),
                    ('sso', 'identity'), ('sandbox', 'platform')) AS f (code, module_code);

                INSERT INTO platform.plan (
                    id, code, name_key, sort_order, max_companies, max_branches,
                    included_fiscal_documents, included_users, included_storage_bytes, created_at, created_by)
                SELECT id::uuid, code, 'plans.names.' || code, sort_order, companies, branches, documents, users, gigabytes * 1073741824,
                       now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('019b0000-0000-7000-8000-000000000001', 'entrepreneur', 1, 1, 1, 300, 2, 1::bigint),
                    ('019b0000-0000-7000-8000-000000000002', 'sme', 2, 1, 3, 2000, 10, 10),
                    ('019b0000-0000-7000-8000-000000000003', 'business', 3, 5, 20, 10000, 30, 50),
                    ('019b0000-0000-7000-8000-000000000004', 'corporate', 4, NULL, NULL, NULL, NULL, NULL))
                    AS p (id, code, sort_order, companies, branches, documents, users, gigabytes);

                -- Cada plan incluye lo de los anteriores: aquí va el primero que trae cada cosa.
                INSERT INTO platform.plan_module (plan_id, module_code, created_at, created_by)
                SELECT p.id, m.code, now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('parties', 1), ('catalog', 1), ('inventory', 1), ('sales', 1), ('currencies', 1), ('taxes', 1),
                    ('purchasing', 2), ('receivables', 2), ('reports', 2), ('accounting', 3), ('integrations', 3)) AS m (code, since)
                  JOIN platform.plan p ON p.sort_order >= m.since;

                INSERT INTO platform.plan_feature (plan_id, feature_code, created_at, created_by)
                SELECT p.id, f.code, now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('e_invoicing', 1), ('multi_warehouse', 2), ('multi_currency', 2), ('lots_serials', 3),
                    ('transit_transfers', 3), ('approvals', 3), ('public_api', 3), ('journal_entries', 3),
                    ('dedicated_database', 4), ('sso', 4), ('sandbox', 4)) AS f (code, since)
                  JOIN platform.plan p ON p.sort_order >= f.since;

                INSERT INTO platform.add_on (
                    code, name_key, sort_order, module_code, extra_branches, extra_fiscal_documents, extra_users,
                    extra_storage_bytes, created_at, created_by)
                SELECT code, 'plans.add_ons.' || code, sort_order, module_code, branches, documents, users, 0, now(), '00000000-0000-0000-0000-000000000001'
                  FROM (VALUES
                    ('pos_register', 1, 'pos', 0, 0, 0), ('extra_branch', 2, NULL, 1, 0, 0),
                    ('users_5', 3, NULL, 0, 0, 5), ('documents_1000', 4, NULL, 0, 1000, 0))
                    AS a (code, sort_order, module_code, branches, documents, users);

                -- Los tenants que ya existían no tenían un plan real: empiezan con el más básico.
                UPDATE platform.tenant SET plan_id = '019b0000-0000-7000-8000-000000000001'
                 WHERE plan_id NOT IN (SELECT id FROM platform.plan);
                INSERT INTO platform.tenant_subscription (tenant_id, id, plan_id, valid_from, created_at, created_by)
                SELECT id, gen_random_uuid(), plan_id, created_at, now(), '00000000-0000-0000-0000-000000000001' FROM platform.tenant;
                """);

            // Segunda defensa de aislamiento entre tenants (RLS forzada) en lo que es de cada uno.
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "tenant_subscription");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "tenant_add_on");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "tenant_entitlement_exception");
            migrationBuilder.EnableTenantRowLevelSecurity(schema: "platform", table: "tenant_feature_flag");

            migrationBuilder.AddForeignKey(
                name: "fk_tenant_plan_plan_id",
                schema: "platform",
                table: "tenant",
                column: "plan_id",
                principalSchema: "platform",
                principalTable: "plan",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "tenant_subscription");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "tenant_add_on");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "tenant_entitlement_exception");
            migrationBuilder.DisableTenantRowLevelSecurity(schema: "platform", table: "tenant_feature_flag");

            migrationBuilder.DropForeignKey(
                name: "fk_tenant_plan_plan_id",
                schema: "platform",
                table: "tenant");

            migrationBuilder.DropTable(
                name: "feature_flag",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "plan_feature",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "plan_module",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "tenant_add_on",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "tenant_entitlement_exception",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "tenant_feature_flag",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "tenant_subscription",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "add_on",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "feature",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "plan",
                schema: "platform");

            migrationBuilder.DropTable(
                name: "module",
                schema: "platform");

            migrationBuilder.DropIndex(
                name: "ix_tenant_name_id",
                schema: "platform",
                table: "tenant");
        }
    }
}
