using Erp.BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erp.BuildingBlocks.Infrastructure.Migrations
{
    /// <summary>
    /// Escrita a mano: importación y exportación de archivos (ADR-0021). Trabajos que procesa el worker por lotes, con su
    /// punto de avance (<c>next_row</c>) para retomarlos; errores por fila y columna; mapeos de columnas de cada usuario y los
    /// archivos subidos o generados, que caducan.
    /// </summary>
    public partial class AddDataTransfer : Migration
    {
        private static readonly string[] Tables = ["transfer_file", "import_job", "import_error", "import_mapping", "export_job"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE infra.transfer_file (
                    tenant_id uuid NOT NULL,
                    id uuid NOT NULL,
                    kind character varying(20) NOT NULL,
                    file_name character varying(255) NOT NULL,
                    content_type character varying(150) NOT NULL,
                    size_bytes bigint NOT NULL,
                    sha256 character varying(64) NOT NULL,
                    content bytea NOT NULL,
                    expires_at timestamp with time zone NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_transfer_file PRIMARY KEY (tenant_id, id)
                );
                CREATE INDEX ix_transfer_file_expires_at ON infra.transfer_file (tenant_id, expires_at);

                CREATE TABLE infra.import_job (
                    tenant_id uuid NOT NULL,
                    id uuid NOT NULL,
                    definition character varying(100) NOT NULL,
                    status character varying(30) NOT NULL,
                    file_id uuid NOT NULL,
                    file_name character varying(255) NOT NULL,
                    format character varying(10) NOT NULL,
                    headers jsonb NOT NULL,
                    mapping jsonb NULL,
                    options jsonb NULL,
                    decimal_separator character(1) NOT NULL DEFAULT '.',
                    skip_invalid boolean NOT NULL DEFAULT false,
                    total_rows integer NULL,
                    processed_rows integer NOT NULL DEFAULT 0,
                    error_rows integer NOT NULL DEFAULT 0,
                    error_count integer NOT NULL DEFAULT 0,
                    errors_truncated boolean NOT NULL DEFAULT false,
                    applied_rows integer NOT NULL DEFAULT 0,
                    skipped_rows integer NOT NULL DEFAULT 0,
                    next_row integer NOT NULL DEFAULT 0,
                    lease_until timestamp with time zone NULL,
                    attempts integer NOT NULL DEFAULT 0,
                    failure character varying(1000) NULL,
                    queued_at timestamp with time zone NULL,
                    started_at timestamp with time zone NULL,
                    finished_at timestamp with time zone NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_import_job PRIMARY KEY (tenant_id, id),
                    CONSTRAINT ck_import_job_decimal_separator CHECK (decimal_separator IN ('.', ','))
                );
                CREATE INDEX ix_import_job_created_by ON infra.import_job (tenant_id, created_by, created_at DESC, id DESC);
                CREATE INDEX ix_import_job_pending ON infra.import_job (tenant_id, queued_at)
                    WHERE status IN ('validation_queued', 'validating', 'import_queued', 'importing');

                CREATE TABLE infra.import_error (
                    tenant_id uuid NOT NULL,
                    job_id uuid NOT NULL,
                    id bigint GENERATED ALWAYS AS IDENTITY,
                    phase character varying(10) NOT NULL,
                    row_number integer NOT NULL,
                    column_name character varying(100) NULL,
                    code character varying(150) NOT NULL,
                    message character varying(1000) NOT NULL,
                    value character varying(300) NULL,
                    args jsonb NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_import_error PRIMARY KEY (tenant_id, job_id, id)
                );
                CREATE INDEX ix_import_error_row ON infra.import_error (tenant_id, job_id, row_number, id);

                CREATE TABLE infra.import_mapping (
                    tenant_id uuid NOT NULL,
                    id uuid NOT NULL,
                    user_id uuid NOT NULL,
                    definition character varying(100) NOT NULL,
                    name character varying(100) NOT NULL,
                    mapping jsonb NOT NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_import_mapping PRIMARY KEY (tenant_id, id)
                );
                CREATE UNIQUE INDEX ux_import_mapping_name ON infra.import_mapping (tenant_id, user_id, definition, lower(name));

                CREATE TABLE infra.export_job (
                    tenant_id uuid NOT NULL,
                    id uuid NOT NULL,
                    list character varying(100) NOT NULL,
                    format character varying(10) NOT NULL,
                    parameters jsonb NOT NULL,
                    language character varying(20) NOT NULL,
                    status character varying(30) NOT NULL,
                    total_rows integer NULL,
                    processed_rows integer NOT NULL DEFAULT 0,
                    file_id uuid NULL,
                    file_name character varying(255) NULL,
                    lease_until timestamp with time zone NULL,
                    attempts integer NOT NULL DEFAULT 0,
                    failure character varying(1000) NULL,
                    queued_at timestamp with time zone NOT NULL,
                    started_at timestamp with time zone NULL,
                    finished_at timestamp with time zone NULL,
                    created_at timestamp with time zone NOT NULL,
                    created_by uuid NOT NULL,
                    updated_at timestamp with time zone NULL,
                    updated_by uuid NULL,
                    CONSTRAINT pk_export_job PRIMARY KEY (tenant_id, id)
                );
                CREATE INDEX ix_export_job_created_by ON infra.export_job (tenant_id, created_by, created_at DESC, id DESC);
                CREATE INDEX ix_export_job_pending ON infra.export_job (tenant_id, queued_at) WHERE status IN ('queued', 'running');
                """);
            foreach (var table in Tables)
            {
                migrationBuilder.EnableTenantRowLevelSecurity("infra", table);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "DROP TABLE infra.export_job; DROP TABLE infra.import_mapping; DROP TABLE infra.import_error; " +
                "DROP TABLE infra.import_job; DROP TABLE infra.transfer_file;");
        }
    }
}
