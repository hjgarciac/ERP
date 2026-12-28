---
status: propuesto
date: 2026-12-27
---

# ADR-0036: Lecturas sin transacción y sentencias preparadas

## Contexto y problema
Emitir una factura de 20 líneas hacía 69 transacciones, casi todas para leer unas pocas filas. Además, PostgreSQL gastaba tanto en interpretar y planificar las
consultas, con sus políticas RLS, como en ejecutarlas. ¿Cómo quitar ese gasto sin debilitar el aislamiento entre tenants ni perder PgBouncer?

## Factores de decisión
* El tenant se fija en cada conexión, y con PgBouncer en modo transacción solo existe dentro de una.
* Leer dentro de una transacción `READ COMMITTED` no da más garantías que leer fuera: cada sentencia ve lo confirmado cuando empieza.
* Hay tenants mil veces más grandes que otros en las mismas tablas.

## Opciones consideradas
* Dejar una conexión abierta durante toda la petición.
* Guardar los maestros en Redis.
* Leer sin transacción, preparar las sentencias y no releer lo mismo en una petición.

## Decisión
Opción elegida: "Leer sin transacción, preparar las sentencias y no releer lo mismo en una petición". La primera deja las conexiones ocupadas mientras la
petición calcula, y la segunda obliga a invalidar en cada módulo.

* **`ReadInTenantAsync`** es para lecturas puras. En modo `Session` no abre transacción; con `TransactionPooler`, o si ya hay una en curso, sí la usa.
  Lo que escribe o bloquea sigue con `ExecuteInTenantTransactionAsync`.
* **Sentencias preparadas**: Npgsql prepara cada consulta desde su segundo uso, hasta `Tenancy:MaxAutoPrepare` por conexión (300; 0 lo desactiva). La cadena
  de conexión manda si trae `Max Auto Prepare`. Con PgBouncer no se toca: depende de su versión.
* **Planes**: el transaccional usa los de PostgreSQL (`auto`). Las conexiones de reportes piden un plan para los valores de cada consulta y no compilan
  (`jit`), porque ahí el tamaño del tenant sí cambia el plan.
* **`RecentReads`** recuerda por 5 segundos lo que un repositorio leyó en la misma petición: moneda, empresa, productos y unidades. Se olvida al
  guardar y no se usa dentro de una transacción.

## Consecuencias
* Positivas:
  * Una factura pasa de 69 transacciones a 7.
* Negativas:
  * Cada conexión guarda sus sentencias: PostgreSQL usa más memoria por conexión. Vigílela si sube el pool.
  * Quien escriba una lectura debe elegir bien el método. Con PgBouncer, una escritura en `ReadInTenantAsync` funcionaría; en modo sesión perdería la
    atomicidad entre sentencias.
  * Un cambio hecho por otra petición en los últimos 5 segundos puede no verse en una que ya había leído ese maestro.
