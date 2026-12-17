---
status: propuesto
date: 2026-12-14
---
# ADR-0019: Movimientos, saldos y reservas de inventario

## Contexto
Ventas y compras mueven existencias dentro de la transacción de su documento. Dos cajas pueden querer la última unidad a la vez, y
el saldo debe poder explicarse siempre con los movimientos que lo formaron.

## Decisión
- **Un libro que solo crece** (`stock_movement`): un trigger impide cambiarlo o borrarlo. Lleva la cantidad del documento y la de la
  unidad base, con signo, y se corrige con otro movimiento. Con series hay un movimiento por cada una.
- **Un saldo por producto, almacén, ubicación y lote** (`stock_balance`), que cambia en la misma transacción que el movimiento. Una variante
  es un producto (ADR-0018). Sin ubicación significa «directamente en el almacén».
- **La última unidad la decide la base de datos.** Se descuenta con un `UPDATE` condicionado a que lo disponible (`on_hand - reserved`)
  alcance; si no cambia ninguna fila, `inventory.insufficient_stock`. No se lee el saldo para decidir.
- **Un solo orden de bloqueo**: productos, lotes, reservas, saldos y series, cada grupo por su llave. Dos documentos con las mismas
  líneas al revés se esperan en vez de interbloquearse.
- **Preparar y luego mover.** `PrepareAsync` valida y lee los otros módulos antes de la transacción; mover solo usa la conexión del
  documento. Un fallo deshace lo suyo con un savepoint, y el documento revierte el resto.
- **El stock negativo lo deciden las reglas** `negative_stock` por empresa, sucursal, almacén o producto; si ninguna aplica, la casilla del
  almacén. Nunca con lotes o series, ni para reservar. El movimiento guarda la versión de las reglas.
- **Una reserva vencida sigue apartada hasta que el worker la suelta**, y mientras tanto se puede despachar. Así una factura que se
  emite en ese instante la consume o la encuentra vencida, pero no las dos cosas.
- **Un lote vencido avisa, no bloquea.** La sugerencia de salida (primero lo que vence antes) sí lo excluye.
- **Cambiar lotes o series y mover se excluyen** con un candado por producto: exclusivo para el catálogo, compartido para los movimientos.
  Cierra lo que ADR-0018 dejó pendiente.
- **El libro se particiona por mes de registro**, no por fecha contable: un documento retroactivo puede tener una fecha sin partición. Su `id`
  usa una secuencia porque PostgreSQL no deja adjuntar particiones con columna de identidad.
- **El libro y los saldos se escriben con SQL**, no con EF Core, que no expresa el descuento condicionado. EF define las tablas y las lee.

## Consecuencias
- El saldo de un producto muy vendido en un mismo lugar es una fila que los documentos se turnan: conviene mover al final de la transacción.
- Un documento llama una sola vez a cada operación, con todas sus líneas; si no, pierde el orden de bloqueo.
- `in_transit` lo llenan las transferencias en dos pasos (ADR-0020).
- El costo de las salidas, el kardex y los cierres de periodo están en ADR-0020. Las entradas llevan costo por unidad base y en la moneda de la empresa.
- El libro, los saldos, los lotes, las series y las reservas no pasan por `audit.audit_log`: el libro ya es su historial.
- Las alertas de saldos negativos y el recosteo están en ADR-0020.

## Confirmación
`tests/Erp.UnitTests/Inventory` y `tests/Erp.IntegrationTests/Inventory`: 50 tareas por la última unidad, 10.000 líneas aleatorias cuyo
saldo es la suma de sus movimientos, documentos cruzados, lotes, series, reservas que vencen mientras se facturan, negativos, permisos,
aislamiento entre tenants y disponibilidad con 200.000 saldos en menos de 100 ms.
