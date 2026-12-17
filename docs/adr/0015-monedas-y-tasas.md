---
status: propuesto
date: 2026-12-13
---
# ADR-0015: Monedas y tasas de cambio

## Contexto
Un documento en divisa debe poder explicarse años después con la tasa exacta que usó. Las tasas cambian varias veces al día,
se corrigen, faltan en festivos y en algunos países tienen muchos dígitos. Cada país las publica de una forma.

## Decisión
- **Módulo `Currencies`** (esquema `currencies`). Las monedas de ISO 4217 y sus decimales van en código: son iguales para todos.
  Cada tenant habilita las suyas y elige redondeo y, si quiere, menos decimales.
- **Una tasa no cambia nunca.** Corregirla o anularla crea otra fila que la reemplaza, con motivo; lo garantiza un trigger. El
  documento guarda el id de la tasa usada.
- **Rige la última tasa registrada hasta la fecha y hora pedidas.** Si es de un día anterior se usa y se advierte, con su
  antigüedad; decidir si se acepta es de quien llama. Una tasa posterior nunca se usa, y sin ninguna es un error.
- **Fecha y hora valor son locales**, sin zona: se comparan con las del documento en la zona de su sucursal. El instante en que
  se registró va aparte, en UTC.
- **Un solo sentido por par y tipo.** Para el contrario se divide por la tasa registrada; una inversa guardada ya estaría
  redondeada y la ida y vuelta no cuadraría.
- **Sin tasas cruzadas**: elegir la moneda intermedia es una decisión contable, no del sistema.
- **Fuentes automáticas** con `IExchangeRateProvider`, que implementan los paquetes de país. El Worker consulta cada fuente una
  vez por pasada, fuera de transacción, y reparte el resultado entre los tenants que la eligieron. Pide también los últimos días,
  para recuperar los perdidos, y los siguientes, porque hay fuentes que publican por adelantado.
- **Una fuente automática no pisa lo que decidió un usuario**, ni siquiera una anulación.
- **Plan**: `multi_currency` se exige para tener más de una moneda habilitada y para las tasas. Los datos no se borran al
  perderla.

## Consecuencias
- Si un tenant opera en dos zonas horarias, la hora de una tasa se entiende como la local de cada sucursal.
- `company_id` existe en las monedas habilitadas, pero siempre vacío: la pantalla habilita
  monedas para todo el tenant.
- No hay caché: elegir la tasa es una lectura por índice.
- La lista de documentos de una tasa está vacía hasta que un módulo implemente `IExchangeRateUsage`.
- ISO 4217 cambia alguna vez: entonces se actualiza la lista y se despliega.

## Confirmación
Pruebas de ida y vuelta (FsCheck) en `tests/Erp.UnitTests/Currencies`; de selección, inmutabilidad, concurrencia y aislamiento en
`tests/Erp.IntegrationTests/Currencies`.
