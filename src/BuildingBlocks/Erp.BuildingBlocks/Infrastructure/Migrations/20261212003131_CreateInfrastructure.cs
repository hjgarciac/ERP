using Erp.BuildingBlocks.Maintenance;
using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.BuildingBlocks.Infrastructure.Migrations
{
    /// <summary>
    /// Escrita a mano: idempotencia, auditoría y bitácora de seguridad (particionadas por mes y solo de inserción) y
    /// tablas de mensajería. Se aplica igual a la base de plataforma y a cada shard.
    /// </summary>
    public partial class CreateInfrastructure : Migration
    {
        private const string MessagingStorageScript = "wolverine_6.68.3.sql";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema("infra");
            migrationBuilder.EnsureSchema("audit");
            migrationBuilder.CreatePartitionFunction();

            migrationBuilder.Sql("""
                CREATE TABLE infra.idempotency_request (
                    tenant_id uuid NOT NULL,
                    scope character varying(400) NOT NULL,
                    key character varying(255) NOT NULL,
                    request_hash character(64) NOT NULL,
                    started_at timestamp with time zone NOT NULL,
                    expires_at timestamp with time zone NOT NULL,
                    completed_at timestamp with time zone NULL,
                    response_status integer NULL,
                    response_content_type character varying(100) NULL,
                    response_body_protected bytea NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_idempotency_request PRIMARY KEY (tenant_id, scope, key)
                );
                CREATE INDEX ix_idempotency_request_tenant_id_expires_at ON infra.idempotency_request (tenant_id, expires_at);
                """);
            migrationBuilder.EnableTenantRowLevelSecurity("infra", "idempotency_request");

            // La clave de partición debe estar en la PK: (tenant_id, occurred_at, id) en lugar de (tenant_id, id).
            migrationBuilder.Sql("""
                CREATE TABLE audit.audit_log (
                    tenant_id uuid NOT NULL,
                    occurred_at timestamp with time zone NOT NULL,
                    id uuid NOT NULL,
                    user_id uuid NOT NULL,
                    action text NOT NULL,
                    module text NOT NULL,
                    entity_type text NOT NULL,
                    entity_id text NOT NULL,
                    changes jsonb NOT NULL,
                    ip_address inet NULL,
                    correlation_id character varying(64) NOT NULL,
                    CONSTRAINT pk_audit_log PRIMARY KEY (tenant_id, occurred_at, id),
                    CONSTRAINT ck_audit_log_action CHECK (action IN ('created', 'updated', 'deleted'))
                ) PARTITION BY RANGE (occurred_at);
                CREATE INDEX ix_audit_log_entity ON audit.audit_log (tenant_id, module, entity_type, entity_id, occurred_at);

                CREATE TABLE audit.security_log (
                    tenant_id uuid NOT NULL,
                    occurred_at timestamp with time zone NOT NULL,
                    id uuid NOT NULL,
                    user_id uuid NULL,
                    event_code text NOT NULL,
                    outcome text NOT NULL,
                    detail jsonb NOT NULL,
                    ip_address inet NULL,
                    correlation_id character varying(64) NOT NULL,
                    CONSTRAINT pk_security_log PRIMARY KEY (tenant_id, occurred_at, id),
                    CONSTRAINT ck_security_log_outcome CHECK (outcome IN ('succeeded', 'denied'))
                ) PARTITION BY RANGE (occurred_at);
                CREATE INDEX ix_security_log_user ON audit.security_log (tenant_id, user_id, occurred_at);

                -- Solo inserción, también para el dueño de la tabla. La retención se hace soltando particiones.
                CREATE FUNCTION audit.reject_change() RETURNS trigger
                LANGUAGE plpgsql
                SET search_path = pg_catalog, pg_temp
                AS $function$
                BEGIN
                    RAISE EXCEPTION '% es de solo inserción', TG_TABLE_NAME USING ERRCODE = 'insufficient_privilege';
                END
                $function$;
                CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON audit.audit_log
                    FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                CREATE TRIGGER insert_only BEFORE UPDATE OR DELETE ON audit.security_log
                    FOR EACH ROW EXECUTE FUNCTION audit.reject_change();
                """);
            foreach (var table in new[] { "audit_log", "security_log" })
            {
                migrationBuilder.EnableTenantRowLevelSecurity("audit", table);
                migrationBuilder.EnableMonthlyPartitions("audit", table);
            }

            migrationBuilder.Sql(ReadScript(MessagingStorageScript));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SCHEMA wolverine CASCADE;");
            migrationBuilder.Sql("DROP SCHEMA audit CASCADE;");
            migrationBuilder.Sql("DROP TABLE infra.idempotency_request;");
            migrationBuilder.Sql("DROP FUNCTION infra.ensure_monthly_partitions(integer);");
        }

        private static string ReadScript(string name)
        {
            var assembly = typeof(CreateInfrastructure).Assembly;
            using var stream = assembly.GetManifestResourceStream($"{typeof(CreateInfrastructure).Namespace}.Sql.{name}")
                ?? throw new System.InvalidOperationException($"Falta el recurso incrustado {name}.");
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
