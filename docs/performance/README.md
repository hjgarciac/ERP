# Rendimiento

Resultado de las pruebas de carga del 27 de diciembre de 2026, antes y después de corregir los principales cuellos de botella. Cómo repetirlas:
[tests/load](../../tests/load/README.md).

## Resultado

Con toda la carga a la vez, en un portátil que también corre k6 y los programas de quien lo usa. «Después» son diez corridas de la misma carga con las
correcciones 1 a 6; tres llevan también la 7 completa, que no cambió los tiempos. Se da la mediana de sus p95 y, entre paréntesis, el menor y el mayor:

| Operación | Objetivo (p95) | Antes | Después | Corridas que cumplen |
|---|---|---|---|---|
| Emitir factura de 20 líneas | < 500 ms | 60 s (tiempo agotado) | 560 ms (362 ms – 7,5 s) | **5 de 10** |
| Existencias: disponibilidad de un producto | < 100 ms | 3,5 s | 62 ms (46 – 505 ms) | 7 de 10 |
| Existencias: lista de saldos | < 100 ms | 4,7 s | 82 ms (52 – 839 ms) | 7 de 10 |
| Existencias: búsqueda con precio | < 100 ms | 5,8 s | 102 ms (64 – 884 ms) | **5 de 10** |
| Reportes | < 3 s | hasta 19,5 s | hasta 3,5 s | 9 de 10, con reservas¹ |
| Importar 3 archivos de 500 filas | sin objetivo | 195 s | 18 – 59 s | |
| Peticiones fallidas | < 1 % | 5,8 % | 0 % | 10 de 10 |

**El objetivo de emisión no está demostrado.** Varía demasiado de una corrida a otra: el mismo código dio 421 ms y 1,13 s con
un cuarto de hora de diferencia. La peor corrida (7,5 s) empezó con el procesador a la mitad de su velocidad habitual, medida con un cálculo fijo antes de cada una.
La mediana de emisión sí es estable, entre 255 y 345 ms salvo en esa corrida (529 ms). Saber si cumple exige otro equipo
([pendiente](#pendiente)). Los tiempos incluyen crear el borrador y emitirlo.

¹ Cada corrida mide unos seis reportes, muy pocos para un p95. Y durante el calentamiento, con la caché vacía, la rotación del tenant de dos millones
de líneas tardó 9 y 11 segundos en la base.

## La carga

| | |
|---|---|
| Tenants | 1.000 con datos, 500 activos, más uno con 2.001.840 líneas de venta |
| Facturas | 1 por segundo y 2 en el pico, de 20 líneas; 2 % en el tenant grande |
| Existencias | 10 consultas por segundo |
| Reportes | 6 por minuto, la mitad en el tenant grande |
| Importaciones | 3 tenants a la vez, 500 productos cada uno |
| Duración | 120 s de calentamiento (no cuenta), 60 s de carga normal, 30 s de pico |

Una factura por segundo entre 500 empresas son unas 7 por hora cada una, y 14 en el pico. **Es una suposición**: la sección 15 del plan, que debía traer los
objetivos de servicio, no está en el repositorio ni en los documentos que lo acompañan. Los objetivos usados son los de las tareas P28 y P29.

La carga se bajó hasta lo que este equipo sostiene. Con 3 facturas por segundo, 6 en el pico y 20 consultas de existencias, la versión de entonces, aún sin
la última corrección, daba 6,3 s de p95 al emitir: los procesos esperaban turno en el procesador.

**Equipo**: Intel i7-8665U (4 núcleos, 8 hilos, 1,9 GHz), Windows 11 con Docker Desktop. En la misma máquina corrían PostgreSQL, Api, Worker, RabbitMQ, Redis,
k6, Grafana y el entorno de desarrollo. Por eso los números comparan versiones y **no dimensionan producción**: solo se ven las mejoras grandes.

## Los cuellos de botella

Salieron de `pg_stat_statements`, de las trazas de Tempo y de un perfil de CPU de la Api.

### 1. El disparador que protege los documentos emitidos recorría de más

Cada línea guardada preguntaba si su documento estaba emitido con una condición `OR` que impedía usar la clave. Era la consulta que más tiempo sumaba, y
empeoraba con el histórico: al sembrar el tenant grande, las compras llevaban 17 minutos sin terminar.

**Corrección**: pregunta por la clave del documento, según la operación (migración `DocumentPartGuardByKey` en ventas y compras). Con ella, las
ventas de ese tenant se siembran en menos de 45 segundos.

### 2. El worker entraba a cada tenant para descubrir que no había nada

Con 1.000 tenants y **sin nadie trabajando**, worker y PostgreSQL gastaban más de cuatro hilos de CPU en unas 3.150 consultas por segundo.

**Corrección**: preguntar primero, por lotes, qué tenants tienen trabajo ([ADR-0035](../adr/0035-trabajo-periodico-por-tenant.md)).

| En reposo | Antes | Después |
|---|---|---|
| CPU del worker | 220 % | 13 % |
| CPU de PostgreSQL | 224 % | 15 % |

### 3. Precio, unidad y producto se buscaban línea por línea

**Corrección**: `ResolveManyAsync` y `ToBaseQuantitiesAsync` responden todas las líneas con las mismas consultas que una. Una prueba lo verifica.

### 4. Al emitir se reescribían los impuestos y las existencias iban de una en una

Recalcular borraba y volvía a insertar todos los impuestos aunque no cambiaran, y cada saldo era un viaje a la base.

**Corrección**: solo se tocan los impuestos que cambian, y los saldos van en un solo lote, en el mismo orden de bloqueo.

### 5. PostgreSQL compilaba los reportes

Medidos solos, 9,2 de sus 26,2 segundos de base se iban en compilar (`jit`).

**Corrección**: las conexiones de reportes no compilan. Con un reporte por segundo, el p95 de los de inventario pasó de 2,89 a 0,94 s y el del tablero de 1,86 a
0,71 s.

### 6. Cada lectura era una transacción que se planificaba de nuevo

Interpretar y planificar costaba tanto como ejecutar, y la misma fila se leía hasta siete veces por factura.

**Corrección**: sentencias preparadas, lecturas sin transacción y no releer un maestro en la misma petición
([ADR-0036](../adr/0036-lecturas-y-sentencias-preparadas.md)).

| Por factura, sin el worker | Al inicio | Tras 3, 4 y 5 | Final |
|---|---|---|---|
| Transacciones | 238 | 69 | 7 |
| Tiempo de ejecución en la base | 208 ms | 62–98 ms | 50 ms |

### 7. El worker releía cada factura siete veces

Ponerla en la fila de envío, cambiar su estado y entregarla cargaban la factura con todas sus líneas para mirar solo el encabezado, y cada cambio de estado
la cargaba dos veces. Además, si el estado fiscal cambiaba mientras se generaba el PDF, guardarlo fallaba y se repetía la conversión entera. En las mediciones
pasó en hasta un 7 % de las facturas, con un PDF fijo en lugar del conversor real, que tarda más.

**Corrección**: esos pasos leen solo el encabezado, una vez, y un choque al guardar el PDF repite el guardado y no la conversión. Dos pruebas lo verifican.

| Por factura, con el worker | Antes | Después |
|---|---|---|
| Lecturas de la factura completa (2 son de la Api) | 9 | 5 |
| Transacciones, incluidas las del trabajo periódico | 53 | 33 |

**No se notó en el tiempo de emisión.** Alternando las dos versiones con la carga completa, el p95 fue de 7,5 s, 472 ms y 1,15 s con la corrección, y de 442 ms,
1,13 s y 421 ms sin ella: el ruido tapa cualquier diferencia. La CPU del worker respecto a la de la Api bajó de 0,94 a 0,84, un indicio y no una prueba. Se
conserva porque quita trabajo inútil y la repetición del PDF.

## Pendiente

En orden de lo que más ayudaría:

1. **Repetir la prueba en un ambiente como el de producción**, con k6 en otra máquina y la carga que diga el plan. Sin esto no se puede dar por cumplido el
   objetivo de emisión, ni medir mejoras pequeñas.
2. **Rotación y ventas por producto en el tenant grande.** Las ventas de un año por producto leen 767.000 bloques: 2,8 s solas y hasta 17 s con mucha
   carga. Habría que resumir también por mes.
3. **El arranque en frío.** La primera factura de una Api recién iniciada tardó unos 15 s mientras .NET compilaba. Publicar con ReadyToRun lo reduciría. Decídalo con
   el despliegue, junto con un calentamiento antes de recibir tráfico.
