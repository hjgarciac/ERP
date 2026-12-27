# Pruebas de carga

Fin de mes con 1.000 tenants: 500 trabajan a la vez y facturan, consultan existencias, importan productos y sacan reportes. Los demás
existen, con sus datos. Un tenant más tiene dos millones de líneas de venta.

Corre en un ambiente propio de Docker ([deploy/load](../../deploy/load/compose.yaml)), que no toca el de desarrollo. Necesita Docker con
unos 8 GB libres, .NET y Node. Resultados y análisis: [docs/performance](../../docs/performance/README.md).

## Correr

```powershell
node tests/load/load.mjs publish
```

Compila Api, Worker, Migrator y Seeder en Release. Repítalo cada vez que cambie el código.

```powershell
node tests/load/load.mjs prepare
```

Crea la base, siembra los tenants y guarda una copia. Tarda unos 20 minutos, una sola vez.

```powershell
node tests/load/load.mjs run --name antes
```

Aplica migraciones pendientes, arranca Api y Worker, corre k6 tres minutos y medio y deja en `artifacts/load/results/antes` el resumen de k6
(`summary.json`) y las consultas más caras (`statements.tsv`, de `pg_stat_statements`). Termina con error si no se cumple un objetivo.

| Orden | Para qué |
|---|---|
| `restore` | Vuelve a los datos recién sembrados. Úsela antes de cada medición que vaya a comparar. |
| `tokens` | Renueva los tokens, para seguir probando a mano contra lo ya encendido. |
| `down` | Borra el ambiente con sus datos y la copia. |

Grafana del ambiente: http://localhost:13000 (carpeta ERP). Guarda una traza de cada veinte.

## Cambiar la carga

Con opciones en mayúsculas, por ejemplo `run --name prueba --INVOICE_RATE 20 --ONLY invoices,stock`:

| Opción | Por defecto | Qué es |
|---|---|---|
| `ACTIVE_TENANTS` | 500 | Tenants que trabajan |
| `INVOICE_RATE`, `INVOICE_PEAK` | 1 y el doble | Facturas de 20 líneas por segundo: normal y en el pico |
| `LARGE_SHARE` | 2 | De cada cien facturas, cuántas emite el tenant grande |
| `STOCK_RATE` | 10 | Consultas de existencias por segundo |
| `REPORT_RATE` | 6 | Reportes por minuto; la mitad en el tenant grande |
| `IMPORTS`, `IMPORT_ROWS` | 3 y 500 | Tenants que importan a la vez y filas de cada archivo |
| `WARMUP`, `STEADY`, `SPIKE` | `120s`, `60s`, `30s` | Duración de cada etapa. El calentamiento no cuenta para los objetivos: aparece como `warmup` |
| `ONLY` | todos | `invoices`, `stock`, `reports`, `imports` |
| `DEBUG` | | Escribe las respuestas que no se esperaban |

Los tokens duran 15 minutos, lo máximo que acepta la Api: una prueba no puede ser más larga.

## Qué no mide

La conversión a PDF (Gotenberg), el correo y el proveedor fiscal son de mentira: son externos y tienen su propia capacidad. La carga y lo
medido comparten máquina, así que los números sirven para comparar versiones, no para dimensionar producción.
