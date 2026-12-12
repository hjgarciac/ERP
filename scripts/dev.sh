#!/usr/bin/env bash
# Entorno local de desarrollo (deploy/local/compose.yaml). Equivalente a scripts/dev.ps1.
#
#   ./scripts/dev.sh up               levanta todo y espera a que esté healthy
#   ./scripts/dev.sh status           estado y salud de los servicios
#   ./scripts/dev.sh logs [servicio]  sigue los logs (todos si no se indica servicio)
#   ./scripts/dev.sh down             detiene y elimina contenedores (conserva los datos)
#   ./scripts/dev.sh reset [--yes]    BORRA los volúmenes y vuelve a levantar desde cero
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
local_dir="$root/deploy/local"
compose_file="$local_dir/compose.yaml"
env_file="$local_dir/.env"

compose() { docker compose -f "$compose_file" --env-file "$env_file" "$@"; }

init_env() {
  if [[ ! -f "$env_file" ]]; then
    cp "$local_dir/.env.example" "$env_file"
    echo "Creado deploy/local/.env a partir de .env.example (valores locales de desarrollo)."
  fi
}

start() {
  init_env
  compose up -d --wait --wait-timeout 300
  cat <<'EOF'

Servicios listos:
  PostgreSQL  localhost:5432  (bases erp_catalog, erp_shard_01; roles erp_app, erp_migrator)
  Redis       localhost:6379
  RabbitMQ    localhost:5672  consola http://localhost:15672
  Keycloak    http://localhost:8080  (realm erp)
  Mailpit     http://localhost:8025  (todo el correo local)
  Grafana     http://localhost:3000  OTLP gRPC localhost:4317 / HTTP localhost:4318
(Puertos por defecto; se cambian en deploy/local/.env.)
EOF
}

usage() { sed -n '2,9p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; }

command="${1:-help}"
case "$command" in
  up) start ;;
  down) compose down --remove-orphans ;;
  reset)
    if [[ "${2:-}" != "--yes" && "${2:-}" != "-y" ]]; then
      read -r -p "Esto BORRA todos los datos locales (PostgreSQL, Redis, RabbitMQ, Keycloak, telemetría). ¿Continuar? (s/N) " answer
      [[ "$answer" =~ ^([sSyY]|si|sí|yes)$ ]] || { echo "Cancelado."; exit 1; }
    fi
    init_env
    compose down --volumes --remove-orphans
    start
    ;;
  logs)
    init_env
    if [[ -n "${2:-}" ]]; then compose logs -f --tail 200 "$2"; else compose logs -f --tail 200; fi
    ;;
  status)
    init_env
    compose ps --format 'table {{.Service}}\t{{.Status}}\t{{.Ports}}'
    ;;
  help | -h | --help) usage ;;
  *) usage; exit 1 ;;
esac
