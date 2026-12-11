---
status: aceptado
date: 2026-12-10
---
# ADR-0001: Monolito modular

## Contexto
ERP con muchos módulos (inventario, ventas, compras, cartera, impuestos…), equipo pequeño y necesidad de
consistencia transaccional entre operaciones. Microservicios añaden costo operativo prematuro.

## Decisión
Un monolito modular: un host HTTP (Erp.Api) y un host de workers (Erp.Worker). Cada módulo expone solo
su proyecto `*.Contracts`, tiene esquema de BD y DbContext propios, y se comunica por Contracts o eventos.

## Consecuencias
- Despliegue y depuración simples; refactor entre módulos barato.
- Los límites deben protegerse con pruebas de arquitectura (NetArchTest) en CI.
- Sin JOIN entre esquemas: algunas consultas requieren proyecciones o read models.
- Un módulo puede extraerse a servicio más adelante si la carga lo justifica.
