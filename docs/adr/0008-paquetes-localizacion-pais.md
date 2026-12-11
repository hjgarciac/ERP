---
status: aceptado
date: 2026-12-10
---
# ADR-0008: Paquetes de localización por país

## Contexto
El producto arranca en Colombia y sigue en Venezuela; cada país tiene impuestos, documentos, formatos
y organismos distintos. Mezclarlos en el núcleo lo volvería imposible de mantener.

## Decisión
Todo lo específico de un país vive en `src/Localization/Erp.Localization.<ISO>`: datos versionados
(`valid_from`/`valid_to`) para el motor de reglas, esquemas JSON de `ext` y plugins que implementan
interfaces definidas en el núcleo o en Contracts.

## Consecuencias
- El núcleo no menciona países, impuestos ni organismos (verificado por prueba en CI).
- Agregar un país = agregar un paquete, no modificar módulos.
- Las interfaces de extensión del núcleo deben diseñarse con al menos dos países en mente.
