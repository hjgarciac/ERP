# Observabilidad

Qué mide el ERP, dónde se ve y qué hacer cuando avisa. La Api y el Worker envían trazas, métricas y logs por OTLP
(`OTEL_EXPORTER_OTLP_ENDPOINT`). Los tableros y las alertas están en [deploy/observability](../deploy/observability).

## Contexto en trazas y logs

Toda traza y todo log de una petición, un mensaje de cola o un trabajo del worker lleva:

| Campo | Qué es |
|---|---|
| `tenant_id` | Tenant al que pertenece. No está en lo que no es de ninguno (arranque, sondas, petición sin token). |
| `correlation_id` | El mismo desde la petición hasta el último mensaje que causó. Es el que devuelve el error a la pantalla (`X-Correlation-Id`). |

**Sin datos personales.** Se quitan de las trazas la IP, el agente de usuario y el usuario; un correo dentro de un log
sale como `[correo]`. Al escribir un log nuevo, use ids, nunca nombres, identificaciones ni correos.

Para seguir un error que reporta un cliente, en Grafana → *Explore* → Loki:

```logql
{service_name=~"erp-.*"} | correlation_id = "el-id-que-vio-el-cliente"
```

## Métricas de negocio

Prometheus cambia los puntos por `_` y agrega la unidad: `erp.documents.issue.duration` es
`erp_documents_issue_duration_seconds`.

| Métrica | Etiquetas | Qué dice | La mide |
|---|---|---|---|
| `erp.http.requests` | `tenant_id`, `status_class` | Peticiones | Api |
| `erp.http.errors` | `tenant_id`, `http.route` | Respuestas 5xx | Api |
| `erp.documents.issued` | `tenant_id`, `document_type` | Documentos emitidos | Api |
| `erp.documents.issue.duration` | `document_type`, `outcome` | Tiempo de emisión: `issued`, `refused` (regla de negocio) o `failed` | Api |
| `erp.fiscal.submissions` | `tenant_id`, `status` | Envíos fiscales que llegaron a cada estado | Worker |
| `erp.fiscal.queue.depth`, `.age` | `tenant_id`, `status` | Envíos sin terminar y edad del más antiguo | Worker |
| `erp.queue.depth` | `queue`, `source` | Mensajes en cada outbox y cola de RabbitMQ | Worker |
| `erp.messaging.queue.time` | `message_type` | Lo que esperó cada mensaje antes de procesarse | Worker |
| `erp.replica.lag` | `shard` | Retraso de la réplica de lectura | Worker |
| `erp.numbering.alerts` | `tenant_id`, `alert` | Series por agotarse, por vencer, agotadas o vencidas | Worker |

Las que el worker mide preguntando a la base o a RabbitMQ se refrescan cada `MetricsProbes:IntervalSeconds` (15 s).

Los tableros cuentan aumentos, y Prometheus no cuenta el primer valor de una serie nueva: tras reiniciar un proceso falta el primer documento
de cada tenant. Para cifras exactas use los reportes del ERP.

Una etiqueta nueva multiplica las series. `tenant_id` está solo donde una alerta o un tablero lo usan; nunca agregue
el id de un documento, un usuario o un producto.

## Tableros

En Grafana, carpeta **ERP**:

- **ERP · Operación**: lo primero que se mira. Emisión, errores, colas, envíos fiscales, réplica.
- **ERP · Un tenant**: lo mismo de un solo tenant, con sus logs.
- **ERP · Recursos**: procesos, conexiones y base de datos.

Son archivos: los cambios hechos en Grafana no se guardan. Para cambiar uno, edítelo en Grafana, exporte el JSON
(*Export → Save as file*) sobre `deploy/observability/dashboards/` y haga commit.

## Alertas

Las reglas están en [erp.rules.yaml](../deploy/observability/alerts/erp.rules.yaml) y se prueban sin levantar nada:

```powershell
docker run --rm --entrypoint promtool -v "${PWD}/deploy/observability/alerts:/rules" prom/prometheus:v3.16.0 test rules /rules/erp.rules.test.yaml
```

Prometheus las evalúa, pero **falta decidir a dónde avisan**: no hay Alertmanager ni contacto de Grafana configurado
(correo, chat o guardia). Mientras tanto se ven en el tablero de operación y en Prometheus → *Alerts*.

### ErpErroresDeUnTenant

Un tenant recibe al menos cinco 5xx en 5 minutos y son más del 5 % de sus peticiones.
En el tablero del tenant vea la ruta que falla y abra sus logs de error. Si pasa en todos, es la base, Redis o un
despliegue; si pasa en uno, suelen ser sus datos o su configuración.

### ErpEmisionLenta

El p95 de emisión pasa de 500 ms durante 5 minutos, con al menos 20 emisiones.
En el tablero de recursos mire conexiones en espera y CPU de la base. Luego abra una traza lenta (Tempo, span
`document.issue`) y vea qué consulta la alarga. El informe de [rendimiento](performance/README.md) dice cómo medirlo.

### ErpColaFiscalDemorada

Un envío fiscal lleva más de 2 minutos sin llegar al proveedor. No cuenta los que el proveedor ya recibió.
Revise en los logs del tenant la respuesta del proveedor. Si el proveedor está caído, el ERP reintenta y pasa a
contingencia solo. Si es un tenant, revise su conexión fiscal.

### ErpEventosFiscalesDemorados

Los documentos emitidos esperan más de 2 minutos antes de convertirse en envío.
Mire la profundidad de `erp.integration-events`: si crece, faltan workers o uno está trabado; si está vacía y crece el
outbox, no hay conexión con RabbitMQ.

### ErpReplicaRetrasada

La réplica de un shard lleva más de 30 s de retraso durante 2 minutos: los reportes muestran datos viejos.
Revise la carga de la réplica y la red. Si no se recupera, quite la conexión de lectura del shard en el catálogo (`platform.tenant_database`) y los
reportes leerán de la primaria.

### ErpNumeracionPorAgotarse

A un tenant se le acaba o se le vence una serie. El cliente ya recibió el aviso dentro del ERP.
Contáctelo si no crea la serie nueva: al agotarse no podrá facturar.

### ErpNumeracionAgotada

Un tenant tiene una serie activa sin números o vencida. Si no tiene otra para ese documento y sucursal, **no puede
facturar**. Debe crear una serie nueva en Organización → Numeración.

### ErpMensajesConError

Hay mensajes que agotaron sus reintentos. Nadie los vuelve a procesar solo.
Busque la causa en los logs del worker por `message_type`, corríjala y devuelva los mensajes a la cola de origen desde
la consola de RabbitMQ (*Move messages*). Todos los handlers son idempotentes.

### ErpSinMedidas

Ningún worker mide las colas desde hace 3 minutos: está detenido o no llega al colector. Sin worker no salen envíos
fiscales, PDF ni correos, y las demás alertas del worker quedan mudas.
