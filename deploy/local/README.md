# deploy/local

Entorno de desarrollo local con Docker Compose: PostgreSQL, RabbitMQ, Redis, Keycloak y
colector OpenTelemetry.

Arranque (pendiente P02): `docker compose -f deploy/local/compose.yaml up -d`

Otros destinos de despliegue (IaC, Helm) irán en carpetas hermanas dentro de `deploy/`.
