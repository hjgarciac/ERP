---
status: aceptado
date: 2026-12-10
---
# ADR-0002: .NET 10 + EF Core + Dapper

## Contexto
Se necesita una plataforma con soporte largo, buen rendimiento, tipado estricto y `decimal` nativo para dinero.

## Decisión
.NET 10 (LTS) con ASP.NET Core Minimal APIs, nullable habilitado y warnings como errores.
EF Core 10 (Npgsql) para el modelo de escritura; Dapper para consultas de lectura pesadas y reportes.

## Consecuencias
- Soporte LTS hasta noviembre de 2028; actualizar a la siguiente LTS antes de esa fecha.
- Fijar el SDK con `global.json` (las máquinas pueden tener SDK más nuevos instalados).
- Dos vías de acceso a datos: las lecturas con Dapper deben respetar el tenant (RLS lo garantiza en BD).
- El dominio no depende de EF Core; el mapeo vive en Infrastructure.
