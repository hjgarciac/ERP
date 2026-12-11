---
status: aceptado
date: 2026-12-10
---
# ADR-0010: Contabilidad — exportación en MVP, asientos automáticos en fase 2

## Contexto
Los clientes iniciales ya usan software contable. Construir contabilidad completa retrasaría el MVP.

## Decisión
En el MVP, los documentos operativos se exportan (archivos/plantillas configurables) para importarlos
en el software contable del cliente. En fase 2, un módulo de contabilidad generará asientos automáticos
a partir de eventos de integración, con reglas de contabilización configurables.

## Consecuencias
- MVP más corto; los eventos de documentos emitidos se diseñan desde ya con datos suficientes para contabilizar.
- Doble trabajo para el cliente (exportar/importar) mientras no exista la fase 2.
- Los formatos de exportación por país/software viven en localización o configuración.
