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
- Hay que sincronizar usuarios/tenants entre Keycloak y el ERP (ver abajo).

## Reparto de responsabilidades (módulo Identity)
- **El ERP** es dueño de la ficha del usuario en su tenant (`identity.app_user`: estado, idioma, zona horaria) y de la
  política de 2FA. **Keycloak** es dueño de contraseña, segundo factor y sesiones. Correo y nombre se copian del token.
- Un cambio en la ficha publica un evento por outbox y el worker aplica a Keycloak el **estado deseado completo**:
  repetir o desordenar mensajes no importa, y si Keycloak no responde se reintenta.
- **Invitación**: enlace de un solo uso que envía Keycloak por su SMTP; el ERP nunca ve ni genera contraseñas.
- **Bloqueo** en dos capas: la Api lo rechaza aunque el token siga vigente (otro proceso lo nota en
  `Identity:UserCacheSeconds`, 10 s) y Keycloak deshabilita la cuenta y cierra sus sesiones. Además la Api rechaza
  tokens emitidos por más de 15 minutos.
- **Cerrar una sesión** impide renovarla, pero su access token vale hasta vencer (5 minutos en el realm local).
- **2FA obligatorio** rige desde el siguiente inicio de sesión; no interrumpe las sesiones abiertas.
- **Eventos de seguridad**: el worker consulta la API de eventos de Keycloak (sin extensión propia que mantener) y los
  copia una sola vez a `audit.security_log`. Los intentos con un correo inexistente no tienen tenant y quedan en Keycloak.
  Si falla la base de un tenant, los demás siguen y ese se reintenta aparte; hay que recuperarlo antes de que Keycloak
  borre los eventos (30 días en el realm local). Los de un tenant suspendido también se guardan.
- **Cambio de correo**: lo hace el usuario en Keycloak y solo vale tras confirmarlo desde el buzón nuevo (acción
  `UPDATE_EMAIL` con `verifyEmail`). Sin eso, cualquiera podría ocupar el correo de otra persona e impedir que la inviten.
  Todo realm del ERP debe tenerlo activado.
- Un correo identifica una sola cuenta del realm, así que una persona no puede estar en dos tenants con el mismo correo.
