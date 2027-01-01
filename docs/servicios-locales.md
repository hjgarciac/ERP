# Guía: levantar, monitorear y detener el entorno local

El entorno local tiene dos partes:

- **Infraestructura en Docker** ([deploy/local/compose.yaml](../deploy/local/compose.yaml)). Se maneja con
  `scripts/dev.ps1` (o `scripts/dev.sh`).
- **Procesos de la aplicación** que corren en tu máquina: `Erp.Api`, `Erp.Worker` y la web (Vite).

Todos los comandos se escriben en PowerShell desde la raíz del repositorio. Los puertos son los de por defecto y se
cambian en `deploy/local/.env`.

## 1. Qué hay y qué falla si falta

| Servicio | Corre en | Dirección | Si no está arriba |
|----------|----------|-----------|-------------------|
| `postgres` | Docker | `localhost:5432` | Nada funciona. |
| `redis` | Docker | `localhost:6379` | La Api no queda lista (caché, idempotencia). |
| `rabbitmq` | Docker | `localhost:5672`, consola http://localhost:15672 | La Api no queda lista; los eventos no llegan al Worker. |
| `keycloak` | Docker | http://localhost:8080 | Nadie puede iniciar sesión. |
| `mailpit` | Docker | http://localhost:8025 | No se ven los correos (invitaciones, avisos). |
| `observability` | Docker | Grafana http://localhost:3000 | Se pierden trazas, métricas y logs en Grafana; la app sigue funcionando. |
| `minio` | Docker | API `localhost:9002`, consola http://localhost:9001 | No se guardan los PDF de los documentos emitidos. |
| `minio-init` | Docker | — | Crea el bucket `erp-documents` y **termina**. Verlo detenido (`Exited (0)`) es normal. |
| `gotenberg` | Docker | `localhost:3100` | No se generan los PDF de los documentos emitidos. |
| `Erp.Api` | Tu máquina | http://localhost:5080 | La web no carga datos. |
| `Erp.Worker` | Tu máquina | sin HTTP | Se emiten documentos, pero **sin PDF**. Tampoco salen invitaciones, 2FA, tasas automáticas, importaciones ni exportaciones. Los eventos esperan en RabbitMQ. |
| Web (Vite) | Tu máquina | http://localhost:5173 | No hay interfaz. |

> El Worker es el que más fácil se olvida, porque la app parece funcionar sin él. Si faltan PDF, correos o
> importaciones, revísalo primero.

## 2. Levantar

Sigue este orden. Abre una terminal para cada proceso de la aplicación.

**1. Infraestructura.** Espera a que todo esté *healthy*:

```powershell
./scripts/dev.ps1 up
```

**2. Migraciones.** Solo si hay migraciones nuevas o la base está vacía. Nunca se aplican al arrancar la app:

```powershell
dotnet run --project tools/Erp.Migrator -- up
```

**3. Api**, en su propia terminal:

```powershell
dotnet run --project src/Host/Erp.Api --launch-profile http
```

**4. Worker**, en otra terminal:

```powershell
dotnet run --project src/Host/Erp.Worker
```

**5. Web**, en otra terminal:

```powershell
npm --prefix web run dev
```

Si usas el app de Claude, las previews `api` y `web` de [.claude/launch.json](../.claude/launch.json) levantan los
pasos 3 y 5. **El Worker no tiene preview**: arráncalo aparte.

**6. Imprenta simulada**, solo para probar la factura digital de Venezuela. Cómo usarla:
[tools/Erp.DigitalPrinterSimulator](../tools/Erp.DigitalPrinterSimulator/README.md).

```powershell
dotnet run --project tools/Erp.DigitalPrinterSimulator
```

## 3. Monitorear

### Revisión rápida

```powershell
./scripts/dev.ps1 status
```

Todos los contenedores deben decir `(healthy)`. `minio-init` no aparece porque ya terminó; `docker compose -f deploy/local/compose.yaml ps -a` lo muestra como `Exited (0)`.

Este bloque revisa todo de una vez: la Api, la web, Keycloak y si los procesos de la aplicación están vivos.

```powershell
$checks = @{ 'Api (ready)' = 'http://localhost:5080/health/ready'; 'Web' = 'http://localhost:5173/'; 'Keycloak' = 'http://localhost:8080/realms/erp/.well-known/openid-configuration'; 'Gotenberg' = 'http://localhost:3100/health' }
foreach ($c in $checks.GetEnumerator()) { try { $r = Invoke-WebRequest $c.Value -UseBasicParsing -TimeoutSec 5; "{0,-12} {1}" -f $c.Key, $r.StatusCode } catch { "{0,-12} CAÍDO ({1})" -f $c.Key, $_.Exception.Message } }
foreach ($p in 'Erp.Api', 'Erp.Worker') { "{0,-12} {1}" -f $p, $(if (Get-Process $p -ErrorAction SilentlyContinue) { 'corriendo' } else { 'DETENIDO' }) }
```

### Salud de la Api

- `GET http://localhost:5080/health/live` responde 200 si el proceso está vivo.
- `GET http://localhost:5080/health/ready` revisa PostgreSQL (plataforma y negocio), Redis, RabbitMQ y Keycloak.
  Devuelve un JSON con cada chequeo y 503 si alguno falla.
- No uses `http://localhost:5080/health`: esa ruta no existe y responde **401** porque exige sesión. No indica
  que la Api esté caída.

```powershell
Invoke-RestMethod http://localhost:5080/health/ready | ConvertTo-Json -Depth 4
```

### Worker

El Worker no expone HTTP. Cada 30 s ejecuta los mismos chequeos que la Api y escribe en su log cada cambio de estado.
En su terminal, busca:

- `Application started`: arrancó bien.
- `Health check ...: Healthy` o `Unhealthy`: el estado de sus dependencias.
- `fail:` seguido de una excepción: un mensaje que no pudo procesar. Ver *Mensajes con error* más abajo.

### Logs

```powershell
./scripts/dev.ps1 logs              # todos los contenedores
./scripts/dev.ps1 logs keycloak     # uno solo
```

Los logs, trazas y métricas de la Api y del Worker también llegan a Grafana (http://localhost:3000 → *Explore*):

- Logs en **Loki**: `service_name="erp-api"` o `service_name="erp-worker"`.
- Trazas en **Tempo**.
- Métricas en **Prometheus**: `job="erp-api"`.
- Tableros en *Dashboards → ERP*, con las alertas. Se explican en [observabilidad.md](observabilidad.md).

### Mensajes con error (RabbitMQ)

Si el Worker no puede procesar un evento tras sus reintentos, el evento pasa a la cola `erp.integration-events.errors`.
Consola: http://localhost:15672 (usuario y clave `RABBITMQ_USER` / `RABBITMQ_PASSWORD` de `deploy/local/.env`),
vhost `erp`, pestaña *Queues*. Desde la terminal:

```powershell
docker exec erp-local-rabbitmq-1 rabbitmqctl -q list_queues -p erp name messages
```

- `erp.integration-events` debería estar en 0 o cerca de 0. Si crece, el Worker está detenido o va atrasado.
- Las colas `wolverine.response.*` son internas de Wolverine; ignóralas.
- Si `erp.integration-events.errors` tiene mensajes, hubo fallos: revisa el log del Worker. Corregir el fallo no
  reprocesa esos mensajes; solo los que lleguen después.

### Documentos electrónicos simulados

En local cualquier tenant puede usar el proveedor simulado. Con el Worker arriba y una empresa con paquete de país:

1. En *Administración → Conexión fiscal*, crea una conexión con el simulador, pruébala y actívala.
2. Emite una factura. En *Documentos electrónicos* aparece validada, con la marca de simulado.
3. Edita la conexión y cambia *Qué debe contestar* para verla rechazada, pendiente o sin respuesta. Sin respuesta, pasa a contingencia después de
   `Localization:Fiscal:ContingencyAfterMinutes` (60 minutos si no se cambia).
4. Para ver el correo, el cliente necesita un contacto activo con correo. Lo recibe Mailpit (http://localhost:8025) en `pruebas@erp.example`, nunca
   el cliente: el mensaje dice a quién le habría llegado. Trae el PDF con el QR y el XML.
5. En el detalle del documento se descargan el PDF y el XML, y se envía otra vez.

El PDF necesita Gotenberg y MinIO. Si no están, el envío queda pendiente y se reintenta solo.

#### Al desplegar

| Sección | Dónde | Para qué |
|---|---|---|
| `Documents:Storage` | Api y Worker | Leer y guardar los PDF. Antes solo la usaba el Worker. |
| `Mail` | Worker | `Host`, `Port`, `Security` (`StartTls`, `Tls` o `None`), `User`, `Password` y `From`. Sin `Host` no se envía correo. |
| `Localization:Fiscal:TestMailbox` | Worker | Buzón que recibe todo lo que no es de producción. Vacío = no se envía. |

Las claves van en variables de entorno o en el almacén de secretos, nunca en el repositorio. Con `Security: None` no se admite usuario: la clave viajaría
sin cifrar.

### Otras consolas

- **Mailpit** (http://localhost:8025): todo el correo que envían el ERP y Keycloak.
- **MinIO** (http://localhost:9001, usuario y clave `MINIO_ROOT_*` de `.env`): el bucket `erp-documents` con los PDF.
- **Keycloak** (http://localhost:8080/admin, `KEYCLOAK_ADMIN_*` de `.env`): usuarios y sesiones del realm `erp`.
- **Base de datos**:

  ```powershell
  docker compose -f deploy/local/compose.yaml exec postgres psql -U postgres -d erp_shard_01
  ```

## 4. Detener

**Api, Worker y web.** Pulsa `Ctrl+C` en la terminal de cada uno. Si quedó un proceso sin terminal:

```powershell
Get-Process Erp.Api, Erp.Worker -ErrorAction SilentlyContinue | Stop-Process
```

Si usas las previews del app de Claude, detenlas desde el app.

**Infraestructura, conservando los datos.** Esta es la forma normal:

```powershell
./scripts/dev.ps1 down
```

**Pausar un solo servicio** sin borrar su contenedor:

```powershell
docker compose -f deploy/local/compose.yaml stop gotenberg
```

```powershell
docker compose -f deploy/local/compose.yaml start gotenberg
```

**Borrar todo y empezar de cero.** ⚠️ Esto **borra todos los datos locales**: bases, usuarios de Keycloak, colas,
PDF y telemetría. Después hay que volver a correr el migrador.

```powershell
./scripts/dev.ps1 reset
```

## 5. Problemas frecuentes

| Síntoma | Causa probable | Qué hacer |
|---------|----------------|-----------|
| Los documentos emitidos no tienen PDF | El Worker, Gotenberg o MinIO no están arriba | Revisa con la sección 3. Para documentos ya emitidos, mira la cola de errores. |
| `/health` responde 401 | Esa ruta no existe | Usa `/health/ready`. |
| `/health/ready` responde 503 | Falla una dependencia | El JSON dice cuál; mira su log con `./scripts/dev.ps1 logs <servicio>`. |
| La web pide iniciar sesión otra vez | Se reinició la web o la Api: la sesión vive en la pestaña | Inicia sesión de nuevo. |
| `dotnet run` falla con "address already in use" | Otra Api sigue corriendo en el 5080 | `Get-Process Erp.Api` y detén la que sobra. |
| `dotnet build` no puede copiar `Erp.Api.exe` | La Api está corriendo y bloquea el archivo | Detén la Api antes de compilar. |
| Keycloak queda `unhealthy` | Falló su script de arranque | `./scripts/dev.ps1 logs keycloak`. |
| No llegan las invitaciones | El Worker está detenido | Arráncalo; mira Mailpit. |
| Un contenedor no aparece en `status` | Se creó después de tu último `up` | `./scripts/dev.ps1 up` crea los que falten sin tocar los demás. |
