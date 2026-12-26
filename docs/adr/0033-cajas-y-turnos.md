---
status: propuesto
date: 2026-12-26
---

# ADR-0033: Cajas, turnos y arqueo de efectivo

## Contexto y problema
Los cajeros ya registran recibos con varios medios de pago ([ADR-0027](0027-cartera-y-cuentas-por-pagar.md)), pero nadie sabe cuánto efectivo debería
haber en cada cajón ni quién responde si falta. ¿Cómo controlarlo sin cambiar los recibos que ya existen?

## Factores de decisión
* Una diferencia debe tener un responsable claro.
* Varios cajeros cobran a la vez en la misma sucursal.
* Quien cuenta no debe saber de antemano cuánto tendría que haber.
* Lo registrado no se edita: se compensa.

## Opciones consideradas
* Un turno por cajero y cajón.
* Un turno compartido por varios cajeros.
* Solo un total de efectivo por sucursal y día.

## Decisión
Opción elegida: "Un turno por cajero y cajón", porque es la única en la que un faltante se atribuye a una persona. Cada cajero tiene su propio cajón.

**Dónde vive.** En el módulo de cartera: el recibo y su turno se guardan en la misma transacción.

**Cajas** (`cash_register`)
* Son de una sucursal, con código único en ella. Se desactivan, no se borran; con un turno abierto no se pueden desactivar.
* Las crea el Administrador (`receivables.cash_register.manage`).

**Turnos** (`cash_session`)
* Una caja tiene a lo sumo un turno abierto, y un cajero también, en todo el tenant. Lo garantizan dos índices únicos parciales, así que se cumple
  aunque dos personas abran en el mismo instante. En una sucursal puede haber tantos turnos simultáneos como cajas.
* Quien abre es el responsable y el único que registra movimientos en él. El turno de otro "no existe" para un cajero;
  el Contador los ve todos (`receivables.cash_session.read`).

**Movimientos** (`cash_movement`)
* La base de apertura, las entradas y las salidas que no son cobros, en cualquier moneda. Son de solo inserción (trigger) y, salvo la base, llevan
  concepto y explicación.
* No se avisa si sale más efectivo del que debería haber, ni la API muestra el esperado de un turno abierto: revelaría la cifra antes del conteo.

**Recibos.** El recibo de quien tiene un turno abierto en esa sucursal queda ligado a él (`payment.cash_session_id`), con cualquier medio de pago; solo
el efectivo entra en el arqueo. Los egresos no se ligan: la plata que sale del cajón se registra como salida.
* `receivables.cash.session_required` (por sucursal, apagado) impide cobrar en efectivo sin turno.
* El recibo toma el turno con `FOR SHARE` y el cierre con `FOR UPDATE`: un cobro a medias se espera, y ninguno entra después del conteo.

**Cierre** (`cash_count`)
* El cajero cuenta por moneda. Si falta una que se movió, se le dice cuál, no cuánto. Lo esperado es base + cobros en efectivo con sus impuestos sobre
  el pago + entradas − salidas, y solo se conoce cuando el turno ya está cerrado. No se reabre ni se vuelve a contar.
* Cada diferencia se valora en la moneda de la empresa con la tasa del día. Si supera `receivables.cash.tolerance` (0 por defecto), el turno queda
  pendiente de revisión. La tolerancia se compara moneda por moneda: un sobrante no tapa un faltante.

**Revisión** (`receivables.cash_session.review`, Contador)
* Deja quién, cuándo y qué concluyó; no cambia el conteo. Quien cerró no puede revisar su turno aunque sea administrador (también lo impide la base).

**Tasas.** Movimientos y conteos guardan su fecha contable (el día en la zona de la sucursal), la tasa y el valor en la moneda de la empresa, como los
recibos. Contar o mover una moneda sin ninguna tasa registrada se rechaza, haya o no diferencia: así el error no delata que la hay.

**Contabilidad** (exportación del [ADR-0027](0027-cartera-y-cuentas-por-pagar.md)). La contrapartida siempre es `treasury.cash.{moneda}`:

| Hecho | Categoría | Sentido |
|---|---|---|
| Otra entrada | `cash.in.other.{moneda}` | crédito |
| Consignación, gasto menor, otra salida | `cash.out.{bank_deposit, expense, other}.{moneda}` | débito |
| Sobrante | `cash.over.{moneda}` | crédito |
| Faltante | `cash.short.{moneda}` | débito |

* `treasury.cash` es todo el efectivo de la empresa, en cajones o en la caja fuerte. La base, su reposición y la entrega al cerrar solo lo cambian de
  sitio, así que no generan asiento.
* La diferencia se registra el día del cierre, sin esperar la revisión. Si la revisión decide cobrársela a alguien, se reclasifica en la contabilidad.

**Por etapas.** Esta decisión cubre todo el control de caja; se construye así:
1. Cajas, apertura y movimientos (hecho).
2. Recibos ligados al turno, conteo, cierre y revisión (hecho).
3. Sobrantes, faltantes y movimientos en la exportación contable (hecho).
4. Pantallas (hecho): «Mi caja» para abrir, mover efectivo, contar y cerrar; «Turnos de caja» para el arqueo y la revisión; «Cajas» para el
   administrador. Mientras el turno está abierto ninguna pantalla dice cuánto se ha cobrado ni cuánto debería haber.

## Consecuencias
* Positivas: cada faltante tiene responsable; los recibos anteriores no cambian; los cajeros de una sucursal no se estorban.
* Negativas: dos personas no pueden cobrar con el mismo cajón a la vez; quien rota de caja debe cerrar antes de abrir otra.
* Un turno solo lo cierra su cajero: si se va sin cerrar, la caja queda ocupada hasta que vuelva.
* Un recibo no se puede anular; un cobro mal registrado aparece como diferencia y se explica en la revisión.

* Quien ya exporta con cuentas propias debe asignar las categorías `cash.*` cuando empiece a usar cajas; si no, la exportación falla y dice cuáles faltan.

## Confirmación
* Unitarias (`CashDeskTests`): códigos, importes, conceptos, explicación obligatoria, tolerancia y estados del turno.
* Integración (`CashDeskApiTests`): turnos simultáneos, dos aperturas a la vez de la misma caja o del mismo cajero, movimientos inmutables, turno ajeno,
  permiso denegado, alcance de sucursal y aislamiento entre tenants; cierre con sobrante y faltante, cobros simultáneos con el cierre, y revisión;
  asientos de caja balanceados, con su fecha y su tasa.
