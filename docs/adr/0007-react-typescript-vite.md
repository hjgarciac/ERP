---
status: aceptado
date: 2026-12-10
---
# ADR-0007: React + TypeScript + Vite

## Contexto
Interfaz SPA densa en formularios y tablas, multi-idioma, accesible y con cliente API tipado.

## Decisión
React 19 + TypeScript estricto + Vite. TanStack Query (estado de servidor) y TanStack Router, react-i18next
(es-CO por defecto), componentes accesibles Radix/shadcn, cliente generado desde OpenAPI, Playwright para e2e.

## Consecuencias
- Ecosistema amplio y contratos tipados de extremo a extremo.
- Todo texto visible pasa por clave de traducción.
- Cambios de API rompen la compilación del frontend (deseable): regenerar el cliente en CI.
