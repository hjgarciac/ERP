# deploy/local

Entorno de desarrollo local con Docker Compose ([compose.yaml](compose.yaml)). Se maneja con
`scripts/dev.ps1` (Windows) o `scripts/dev.sh` (Linux/macOS): `up | status | logs [servicio] | down | reset`.

Cómo levantar, monitorear y detener todo el entorno, incluidos `Erp.Api`, `Erp.Worker` y la web:
[docs/servicios-locales.md](../../docs/servicios-locales.md).

Las variables están en `.env` (copia de [.env.example](.env.example), ignorado por git). Son valores de
desarrollo, no secretos reales. Todos los puertos se publican solo en `127.0.0.1`.

## Servicios

| Servicio | Imagen | Puerto(s) | Healthcheck |
|----------|--------|-----------|-------------|
| `postgres` | `postgres:17-alpine` | 5432 | `pg_isready` por TCP |
| `redis` | `redis:8-alpine` (con contraseña, AOF) | 6379 | `redis-cli ping` |
| `rabbitmq` | `rabbitmq:4-management-alpine`, vhost `erp` | 5672, consola 15672 | `rabbitmq-diagnostics check_port_connectivity` |
| `keycloak` | `quay.io/keycloak/keycloak:26.8.2` (`start-dev`) | 8080 (gestión 9000 interno) | `/health/ready` |
| `mailpit` | `axllent/mailpit:v1.35.0` | bandeja web 8025, SMTP 1025 | `mailpit readyz` |
| `observability` | `grafana/otel-lgtm:0.42.0` | Grafana 3000, OTLP gRPC 4317 / HTTP 4318 | `/tmp/ready` |
| `minio` | Chainguard `minio` (fijada por digest) | API 9002, consola 9001 | `mc ready local` |
| `minio-init` | la misma | — | Crea el bucket `erp-documents` y termina (`Exited (0)` es normal) |
| `gotenberg` | `gotenberg/gotenberg:8.25.1` | 3100 | `/health` |

Volúmenes nombrados: `postgres-data`, `redis-data`, `rabbitmq-data`, `keycloak-data`, `observability-data`, `minio-data`.
`down` los conserva; `reset` los borra.

## PostgreSQL

[postgres/init/10-roles-and-databases.sh](postgres/init/10-roles-and-databases.sh) corre solo con el volumen
vacío (primer `up` o tras `reset`):

| Rol | Atributos | Uso |
|-----|-----------|-----|
| `postgres` | superusuario | Administración manual. La app y el migrador **nunca** lo usan. |
| `erp_migrator` | sin superusuario | Dueño de `erp_catalog` y `erp_shard_01` y de los esquemas que crean las migraciones. Solo `tools/Erp.Migrator`. |
| `erp_app` | `NOSUPERUSER NOBYPASSRLS` | `Erp.Api` y `Erp.Worker`. Recibe solo `SELECT/INSERT/UPDATE/DELETE` sobre lo que crea `erp_migrator` (privilegios por defecto), así que RLS aplica y no puede hacer DDL. |

| Base | Contenido |
|------|-----------|
| `erp_catalog` | Catálogo de plataforma (esquema `platform`): `tenant` y `tenant_database` (shards con cadena de conexión cifrada con Data Protection). |
| `erp_shard_01` | Base compartida de tenants: un esquema por módulo con RLS. |

```bash
docker compose -f deploy/local/compose.yaml exec postgres psql -U postgres -d erp_shard_01
```

## Keycloak

Consola: http://localhost:8080/admin (usuario/clave `KEYCLOAK_ADMIN_*` de `.env`). El realm `erp` se importa de
[keycloak/realm-erp.json](keycloak/realm-erp.json) en el primer arranque; los `${...}` del archivo se resuelven
con variables de entorno del contenedor. En cada arranque [keycloak/start.sh](keycloak/start.sh) aplica al realm que ya existe
los ajustes del archivo, los permisos de `erp-api` y los roles, clientes y usuarios que falten, sin borrar nada. Cambiar un cliente
o un usuario que **ya existe** sigue necesitando la consola o `reset`. Si falla, el contenedor queda `unhealthy`; mira su log.

- **`erp-web`**: cliente público, Authorization Code + PKCE `S256` obligatorio, sin password grant.
  Redirect/origen `KEYCLOAK_WEB_ORIGIN` (Vite, `http://localhost:5173`). Los access tokens llevan
  `aud: erp-api` y el claim `tenant_id` (atributo de usuario, editable solo por administradores).
- **`erp-api`**: cliente confidencial; audiencia de los tokens y cuenta de servicio (client credentials) para
  procesos internos. Secreto: `KEYCLOAK_ERP_API_CLIENT_SECRET`.
- **2FA TOTP**: la exige cada tenant en *Administración → Seguridad*. El worker asigna entonces la acción requerida
  *Configure OTP* a quien no la tenga y Keycloak la pide en el siguiente inicio de sesión.
- **Correo**: Keycloak envía las invitaciones por SMTP y en local las recibe **Mailpit** (http://localhost:8025); nada
  llega a buzones reales. Se cambia con `KEYCLOAK_SMTP_HOST`, `KEYCLOAK_SMTP_PORT` y `KEYCLOAK_SMTP_FROM`.
- **Cambio de correo**: Keycloak exige confirmarlo desde el buzón nuevo (acción requerida *Update Email*).
- **Eventos**: el realm guarda los de acceso y credenciales; `Erp.Worker` los copia a `audit.security_log`.
- **Refresh tokens rotativos**: cada uno sirve una sola vez.
- Usuario de prueba `dev` (clave `KEYCLOAK_DEV_USER_PASSWORD`, tenant `KEYCLOAK_DEV_TENANT_ID`). `Erp.Migrator up` crea
  en Development ese tenant y lo registra como su administrador; si cambias el tenant, cambia también
  `Migrator:DevelopmentTenant:Id`.
- Usuario `platform-admin` (clave `KEYCLOAK_DEV_SUPERADMIN_PASSWORD`) con el rol de realm `platform-superadmin`,
  sin tenant: al entrar a la web llega a la consola de plataforma (`/platform`: organizaciones, planes, uso y despliegue). También
  es el único que puede llamar a `POST /api/v1/platform/test-tenants` (habilitado solo en Development con
  `Platform:TestTenants:Enabled`). Ese endpoint crea el tenant e invita a su administrador: con `Erp.Worker` en
  marcha, le llega el correo a Mailpit con el enlace para definir su contraseña.
- La cuenta de servicio de `erp-api` tiene `realm-management` `manage-users`/`view-users`/`query-users`/`view-events`.
- Si la ficha de un usuario dice que el servicio de identidad no responde, vuelve a ejecutar `up`.
- En un entorno creado antes de que el realm fijara el id de `dev`, ese usuario conserva su id antiguo en Keycloak. Si no puede
  entrar al ERP, usa `reset` (**borra todos los datos locales**) y vuelve a correr el migrador.

## Observabilidad

`grafana/otel-lgtm` reúne colector OpenTelemetry, Prometheus, Loki, Tempo y Grafana en un contenedor.
`Erp.Api` y `Erp.Worker` exportan por OTLP gRPC a `localhost:4317`. En Grafana (http://localhost:3000,
*Explore*): trazas en Tempo, métricas en Prometheus (`job="erp-api"`), logs en Loki (`service_name="erp-api"`).

Los tableros (carpeta **ERP**) y las alertas salen de [`deploy/observability`](../observability): qué mide cada uno y qué hacer con
cada alerta, en [docs/observabilidad.md](../../docs/observabilidad.md).

El ambiente de pruebas de carga está aparte, en [`deploy/load`](../load); se maneja desde [`tests/load`](../../tests/load/README.md).

Otros destinos de despliegue (IaC, Helm) irán en carpetas hermanas dentro de `deploy/`.
