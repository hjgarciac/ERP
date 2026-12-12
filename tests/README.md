# tests

Pruebas automatizadas:
- Unitarias (xUnit) de reglas de dominio, con propiedades (FsCheck) en dinero/stock.
- Integración con Testcontainers (PostgreSQL y RabbitMQ reales, nunca in-memory), incluida fuga entre tenants.
- Arquitectura (NetArchTest): verifica las reglas de dependencia de CLAUDE.md.
- Carga (k6).
