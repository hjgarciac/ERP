---
status: aceptado
date: 2026-12-10
---
# ADR-0009: Facturación electrónica Colombia vía proveedor tecnológico

## Contexto
La facturación electrónica en Colombia exige validación ante la DIAN, firma digital y formatos que
cambian con la normativa. Ser proveedor tecnológico habilitado propio es costoso y lento.

## Decisión
Integrar con un proveedor tecnológico autorizado mediante un plugin en `Erp.Localization.CO`, detrás de
una interfaz genérica de "emisión de documento electrónico". El envío ocurre en un worker vía outbox.
La elección del proveedor concreto queda pendiente (requiere análisis comercial y legal).

## Consecuencias
- Time-to-market menor; la normativa la absorbe el proveedor.
- Costo por documento y dependencia de un tercero; la interfaz permite cambiar de proveedor.
- Estados asíncronos del documento (pendiente, aceptado, rechazado) y reintentos idempotentes.
