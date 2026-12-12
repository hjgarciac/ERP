#!/usr/bin/env bash
# Arranca Keycloak y pone al día el realm `erp`.
#
# `--import-realm` solo actúa si el realm no existe: un entorno creado antes de un cambio en realm-erp.json se quedaría con
# la configuración vieja (p. ej. sin permisos para la cuenta de servicio, y la Admin API responde 401). Por eso, en cada
# arranque se aplica aquí lo que falte. Es idempotente y no toca los usuarios existentes, sus claves ni sus sesiones.
#
# Al terminar deja el marcador que comprueba el healthcheck. Si falla, el contenedor queda `unhealthy` y el motivo, en el log.
set -euo pipefail
shopt -s inherit_errexit

readonly realm_file=/opt/keycloak/data/import/realm-erp.json
readonly marker=/tmp/realm-synced

kcadm() { /opt/keycloak/bin/kcadm.sh "$@" --config /tmp/kcadm.config; }

is_ready() {
  { exec 3<>/dev/tcp/127.0.0.1/9000 &&
    printf 'GET /health/ready HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n' >&3 &&
    grep -q '"UP"' <&3; } 2>/dev/null
}

# El archivo con sus ${KEYCLOAK_...} resueltos, como hace la importación. Los demás ${...} son de Keycloak.
render_realm() {
  local content name
  content="$(<"$realm_file")"
  for name in $(compgen -e KEYCLOAK_); do
    content="${content//"\${$name}"/${!name}}"
  done
  printf '%s' "$content"
}

sync_realm() {
  until is_ready; do sleep 1; done
  KC_CLI_PASSWORD="$KC_BOOTSTRAP_ADMIN_PASSWORD" kcadm config credentials \
    --server http://localhost:8080 --realm master --user "$KC_BOOTSTRAP_ADMIN_USERNAME"

  # Ajustes del realm (correo, eventos, sesiones, textos).
  render_realm | kcadm update realms/erp -f -
  kcadm update authentication/required-actions/UPDATE_EMAIL -r erp \
    -s alias=UPDATE_EMAIL -s 'name=Update Email' -s providerId=UPDATE_EMAIL -s enabled=true -s defaultAction=false \
    -s priority=70 -s 'config.verifyEmail=true'

  # Roles, clientes y usuarios que falten; los que ya existen se dejan como están.
  render_realm | kcadm create partialImport -r erp -s ifResourceExists=SKIP -f - -o >/dev/null

  # Cuenta de servicio de erp-api: permisos sobre la Admin API y que su token los lleve.
  local api management scope role roles='['
  api="$(client_id erp-api)"
  management="$(client_id realm-management)"
  for scope in basic roles kc-admin-api; do
    kcadm update "clients/$api/default-client-scopes/$(scope_id "$scope")" -r erp -n -b '{}'
  done
  for role in manage-users view-users query-users view-events; do
    kcadm add-roles -r erp --uusername service-account-erp-api --cclientid realm-management --rolename "$role"
    roles+="$(kcadm get "clients/$management/roles/$role" -r erp),"
  done
  kcadm create "clients/$api/scope-mappings/clients/$management" -r erp -b "${roles%,}]"
}

client_id() { kcadm get clients -r erp -q "clientId=$1" --fields id --format csv --noquotes; }
scope_id() { kcadm get client-scopes -r erp --fields id,name --format csv --noquotes | sed -n "s/,$1\$//p"; }

rm -f "$marker"
(
  trap 'echo "ERROR: no se pudo poner al día el realm erp; revisa los mensajes anteriores." >&2' EXIT
  sync_realm
  trap - EXIT
  touch "$marker"
  echo "Realm erp al día."
) &
exec /opt/keycloak/bin/kc.sh "$@"
