# Receivables (cartera y cuentas por pagar)

Ver [ADR-0027](../../../docs/adr/0027-cartera-y-cuentas-por-pagar.md).

- `Erp.Modules.Receivables.Contracts`: lo único que otros módulos usan.
  - `IReceivablesLedger`: ventas y compras registran la partida de cada documento al emitirlo y la cancelan al anularlo.
  - `ICustomerCreditApi`, `IInvoicePaymentsApi`: cupo de crédito y pagos aplicados, para ventas.
  - `IDocumentReceiptsApi`: el recibo de una venta de contado, en la transacción que la emite ([ADR-0034](../../../docs/adr/0034-cobro-al-emitir.md)).
- `Erp.Modules.Receivables`: partidas, recibos de caja y comprobantes de egreso, aplicaciones y desaplicaciones,
  diferencia en cambio realizada, revaluación de cierre, antigüedad y la exportación contable (`/api/v1/receivables/...`).

Parámetros: `receivables.balance.indexed` (saldo indexado en la moneda de referencia) y `receivables.rates.rate_type`
(tipo de tasa para pagos y revaluaciones). De las cajas ([ADR-0033](../../../docs/adr/0033-cajas-y-turnos.md)):
`receivables.cash.session_required` (turno obligatorio para cobrar en efectivo) y `receivables.cash.tolerance` (diferencia sin revisión).
Categorías contables de las cajas: `cash.in.*`, `cash.out.*`, `cash.over.*` y `cash.short.*`. Impuestos sobre pagos: conjunto de reglas `payment_taxes`.
