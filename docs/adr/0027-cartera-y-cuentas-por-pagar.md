# ADR-0027: Cartera, cuentas por pagar, diferencia en cambio y exportación contable

Estado: propuesto.

## Contexto
El MVP necesita (P23, sección bimonetaria del plan):
* saldos por documento y tercero, vencimientos según condiciones de pago y antigüedad de cartera;
* recibos de caja y comprobantes de egreso con varios medios de pago (efectivo, transferencia, tarjeta, en divisa), aplicados a
  una o varias facturas, anticipos y saldos a favor, y desaplicación;
* el medio de pago como atributo de reglas, para que un paquete de país defina impuestos sobre pagos;
* diferencia en cambio realizada al aplicar en otra moneda o a otra tasa, con una política opcional de saldo indexado;
* revaluación de saldos abiertos en divisa al cierre (no realizada) con reverso al día siguiente;
* el límite de crédito real para ventas (reemplaza el provisional de P20);
* un archivo de movimientos contables configurable para importar en el software contable del cliente.

## Decisión
1. **Módulo `receivables`** (esquema propio) con un libro de *partidas* (`open_item`): cada documento que genera deuda o
   saldo a favor es una partida con lado (`receivable`/`payable`), naturaleza (`charge`/`credit`), importe en su moneda y
   valor en libros en la moneda de la empresa (con la tasa del documento). Las aplicaciones (`allocation`) cruzan un abono
   con un cargo del mismo tercero, empresa y lado.
2. **Registro desde los documentos**: ventas (factura, nota débito, nota crédito) y compras (factura y nota crédito de
   proveedor) registran su partida con `IReceivablesLedger` (Contracts) en la misma transacción de la emisión. Para eso el
   motor de documentos gana `INumberedEffect`: efectos que corren después de asignar el número. La nota crédito se aplica
   sola (`automatic`) a la factura que corrige; anularla la desaplica. Anular un documento con aplicaciones manuales falla.
   Si el módulo no está, ventas y compras registran uno vacío (`TryAdd`); cartera los reemplaza (`RemoveAll`).
3. **Escritura con Dapper sobre la transacción del llamador** (como el inventario, ADR-0019): `FOR UPDATE` ordenado por id
   sobre las partidas; los recibos, sus líneas, vencimientos y revaluaciones son de solo inserción (trigger
   `audit.reject_change()`); RLS en todas las tablas. Los recibos se numeran al emitir con `INumberingService`
   (`receivables.receipt`, `receivables.disbursement`).
4. **Diferencia en cambio realizada**: al aplicar, cada lado entrega la parte proporcional de su valor en libros (la última
   aplicación entrega lo que queda, para cerrar en cero exacto). La diferencia es `abono − cargo` en lo que se cobra y
   `cargo − abono` en lo que se paga (positiva = ingreso). Pagos en otra moneda se convierten con la tasa del día (tipo
   configurable `receivables.rates.rate_type`) o con importes pactados en ambas monedas.
5. **Saldo indexado** (`receivables.balance.indexed`, por tenant): si el documento tiene moneda de referencia, la partida se
   lleva en esa moneda; cada pago se convierte a la tasa de su fecha y la diferencia con el valor facturado sale por el
   mismo mecanismo del punto 4.
6. **Revaluación de cierre**: por empresa y fecha, revalúa el saldo abierto *a esa fecha* (incluye lo que se pagó después)
   con la tasa de cierre; guarda una línea por partida y un reverso con fecha del día siguiente. No toca el valor en libros
   de las partidas. Una revaluación vigente por empresa y fecha.
7. **Impuestos sobre pagos por reglas**: definición `receivables.payment_taxes` (conjunto `payment_taxes`) con atributos
   `payment.kind`, `payment.method`, `payment.currency`, `payment.foreign_currency`, `payment.base_amount` y `branch.code`;
   cada regla aplicada da `tax_code` y `rate_percent` sobre la línea. Sin conjunto publicado, no hay impuestos. El núcleo no
   conoce ningún impuesto concreto.
8. **Límite de crédito**: cartera implementa `IPartyCreditUsage` (lo que debe el cliente menos lo que tiene a favor, en todas
   las monedas, convertido a la del límite con la tasa de hoy) e `IInvoicePaymentsApi` (pagos aplicados a un documento),
   que ventas ya usaba para el cupo y la anulación.
9. **Exportación contable**: cada módulo aporta `IAccountingMovementSource` (BuildingBlocks): asientos balanceados en la
   moneda de la empresa con cuentas por *categoría* (`sales.revenue.{categoría}`, `receivables.customer`,
   `treasury.{medio}.{moneda}`, `fx.realized.gain`...). Ventas y compras los derivan de sus documentos con
   `DocumentPostingProfile`; inventario aporta los ajustes; cartera, recibos, egresos, diferencia realizada y revaluación.
   El formato (`export_layout`) define columnas, separadores, formato de fecha y la cuenta de cada categoría; se usa la
   categoría más concreta que tenga cuenta. Sin formato se exporta con la categoría como cuenta. Si falta una cuenta, la
   exportación falla con la lista, salvo `allowUnmapped=true`.
10. **Pantallas** (`web/src/features/receivables`): cuentas por cobrar y por pagar (documentos con saldo, antigüedad, detalle con
   aplicar y desaplicar), recibos y egresos (lista, detalle y registro con varios medios y monedas) y exportación contable
   (revaluación de cierre, descarga y editor de formatos). Las respuestas traen el nombre del tercero, leído de Terceros por
   su Contract. Al aplicar a varias facturas sin importe, se cancelan en el orden pedido y se omiten las que ya no alcanzan.

## Consecuencias
* Positivas:
  * La cartera cuadra por construcción: saldo = importe − aplicado, y el valor en libros cierra en cero al saldarse.
  * Ventas y compras no conocen la cartera: solo su Contract.
  * Un paquete de país define impuestos sobre pagos y cuentas contables sin tocar el núcleo.
* Negativas:
  * Anular un documento y aplicarle un pago a la vez puede bloquearse mutuamente (orden de bloqueo distinto); PostgreSQL
    aborta una de las dos y se reintenta.
  * La exportación recorre los movimientos de inventario particionados por fecha de creación, no contable.
  * Los asientos de compras y ventas no incluyen el costo de ventas ni la entrada al inventario (fuera del MVP).
  * `// TODO-LEGAL`: quién soporta cada impuesto sobre pagos y su cuenta los define el paquete de país.

## Confirmación
* Unitarias (`tests/Erp.UnitTests/Receivables`): proporción del valor en libros, signo de la diferencia realizada y no
  realizada, antigüedad, reparto de cuotas indexadas, propiedad aleatoria «saldo = factura − pagos y el libro cierra en cero»,
  formato del archivo contable.
* Integración (`tests/Erp.IntegrationTests/Receivables`): pago parcial y total de una factura de venta a crédito con el cupo
  liberado; pago en divisa a otra tasa (ingreso) y egreso a otra tasa (pérdida); revaluación y reverso; anticipo aplicado
  después y desaplicado; factura y nota crédito de proveedor; cargos y pagos al azar que cuadran; exportación de un periodo
  con cuentas mapeadas; permiso denegado, alcance de sucursal y aislamiento entre tenants.
