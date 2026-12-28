# tests

Pruebas automatizadas:
- Unitarias (xUnit) de reglas de dominio, con propiedades (FsCheck) en dinero/stock.
- Integración con Testcontainers (PostgreSQL y RabbitMQ reales, nunca in-memory), incluida fuga entre tenants.
- Arquitectura (NetArchTest): verifica las reglas de dependencia de CLAUDE.md.
- Conformidad de los paquetes de país (`Erp.LocalizationConformance`): cada paquete con cada tipo de documento y sus casos dorados.
- Carga (k6), con su propio ambiente: [load/README.md](load/README.md). Resultados en [docs/performance](../docs/performance/README.md).
