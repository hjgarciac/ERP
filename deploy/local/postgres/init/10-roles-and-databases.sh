#!/usr/bin/env bash
# Se ejecuta UNA vez, cuando el volumen de datos está vacío (docker-entrypoint-initdb.d).
# Para volver a aplicarlo: scripts/dev.(ps1|sh) reset.
#
#   erp_migrator  dueño de las bases y de los esquemas; lo usa SOLO tools/Erp.Migrator (DDL).
#   erp_app       rol de la aplicación: sin superusuario y sin BYPASSRLS, para que RLS aplique.
#                 Recibe DML sobre lo que cree erp_migrator mediante privilegios por defecto.
#
#   erp_catalog   base de plataforma (catálogo de tenants, planes, usuarios).
#   erp_shard_01  base compartida de tenants (esquemas de módulos con RLS).
# Sin "set -u": si el archivo no es ejecutable, el entrypoint lo carga con "source" y heredaría la opción.
set -eo pipefail

: "${ERP_MIGRATOR_PASSWORD:?Falta ERP_MIGRATOR_PASSWORD}"
: "${ERP_APP_PASSWORD:?Falta ERP_APP_PASSWORD}"

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v migrator_password="$ERP_MIGRATOR_PASSWORD" \
  -v app_password="$ERP_APP_PASSWORD" <<'SQL'
CREATE ROLE erp_migrator LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  PASSWORD :'migrator_password';
CREATE ROLE erp_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  PASSWORD :'app_password';

-- Ninguno de los dos puede entrar a la base de administración.
REVOKE CONNECT ON DATABASE postgres FROM PUBLIC;

CREATE DATABASE erp_catalog OWNER erp_migrator ENCODING 'UTF8' TEMPLATE template0;
CREATE DATABASE erp_shard_01 OWNER erp_migrator ENCODING 'UTF8' TEMPLATE template0;
SQL

for database in erp_catalog erp_shard_01; do
  psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname "$database" -v db="$database" <<'SQL'
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT, TEMPORARY ON DATABASE :"db" TO erp_app;

-- Esquema public: sin objetos de negocio; nadie crea en él salvo el migrador.
ALTER SCHEMA public OWNER TO erp_migrator;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO erp_app;

-- Lo que cree erp_migrator (esquemas de módulos, tablas, secuencias) queda accesible para erp_app,
-- solo con DML: nunca DDL, nunca TRUNCATE ni REFERENCES.
ALTER DEFAULT PRIVILEGES FOR ROLE erp_migrator GRANT USAGE ON SCHEMAS TO erp_app;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_migrator GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO erp_app;
ALTER DEFAULT PRIVILEGES FOR ROLE erp_migrator GRANT USAGE, SELECT ON SEQUENCES TO erp_app;
SQL
done

echo "erp: roles erp_migrator/erp_app y bases erp_catalog/erp_shard_01 creados."
