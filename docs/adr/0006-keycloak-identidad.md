---
status: aceptado
date: 2026-12-10
---
# ADR-0006: Keycloak como proveedor de identidad

## Contexto
Se requiere OIDC estándar, 2FA, SSO futuro con clientes empresariales y no implementar gestión de
contraseñas propia.

## Decisión
Keycloak (OIDC) como proveedor de identidad, con 2FA TOTP. El token incluye el claim de tenant; los
permisos finos (`modulo.recurso.accion`) y el alcance de datos se resuelven en el ERP.

## Consecuencias
- Estándares abiertos; se puede cambiar de proveedor OIDC sin tocar el dominio.
- Licencia Apache 2.0; requiere operación propia (alta disponibilidad, respaldos, actualizaciones).
- Hay que sincronizar usuarios/tenants entre Keycloak y el módulo plataforma.
