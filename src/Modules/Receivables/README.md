# Receivables (cartera)

Pendiente (P23). Por ahora solo existe `Erp.Modules.Receivables.Contracts`:

- `ICustomerCreditApi`: límite de crédito del cliente y lo que ya tiene comprometido. Ventas lo usa al emitir facturas a
  crédito y pedidos. Mientras cartera no exista, Sales registra una implementación provisional que toma el límite y lo usado
  de Terceros (`IPartiesApi.GetCreditAsync`).
