<#
.SYNOPSIS
  Entorno local de desarrollo (deploy/local/compose.yaml). Equivalente a scripts/dev.sh.

.EXAMPLE
  ./scripts/dev.ps1 up                 # levanta todo y espera a que esté healthy
  ./scripts/dev.ps1 status             # estado y salud de los servicios
  ./scripts/dev.ps1 logs keycloak      # sigue los logs (todos si no se indica servicio)
  ./scripts/dev.ps1 down               # detiene y elimina contenedores (conserva los datos)
  ./scripts/dev.ps1 reset -Force       # BORRA los volúmenes y vuelve a levantar desde cero
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [ValidateSet('up', 'down', 'reset', 'logs', 'status', 'help')]
    [string] $Command = 'help',

    [Parameter(Position = 1)]
    [string] $Service,

    # reset: no pedir confirmación.
    [switch] $Force
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$localDir = Join-Path $root 'deploy/local'
$composeFile = Join-Path $localDir 'compose.yaml'
$envFile = Join-Path $localDir '.env'
$envExample = Join-Path $localDir '.env.example'

function Invoke-Compose {
    param([Parameter(ValueFromRemainingArguments = $true)] [string[]] $Arguments)
    # docker compose escribe el progreso en stderr; en Windows PowerShell 5.1 eso sería un error terminante.
    # El fallo real se detecta por el código de salida.
    $ErrorActionPreference = 'Continue'
    & docker compose -f $composeFile --env-file $envFile @Arguments
    if ($LASTEXITCODE -ne 0) { throw "docker compose $($Arguments -join ' ') falló (código $LASTEXITCODE)." }
}

function Initialize-EnvFile {
    if (-not (Test-Path $envFile)) {
        Copy-Item $envExample $envFile
        Write-Host "Creado deploy/local/.env a partir de .env.example (valores locales de desarrollo)."
    }
}

function Start-Environment {
    Initialize-EnvFile
    Invoke-Compose up -d --wait --wait-timeout 300
    Write-Host ''
    Write-Host 'Servicios listos:'
    Write-Host '  PostgreSQL  localhost:5432  (bases erp_catalog, erp_shard_01; roles erp_app, erp_migrator)'
    Write-Host '  Redis       localhost:6379'
    Write-Host '  RabbitMQ    localhost:5672  consola http://localhost:15672'
    Write-Host '  Keycloak    http://localhost:8080  (realm erp)'
    Write-Host '  Mailpit     http://localhost:8025  (todo el correo local)'
    Write-Host '  Grafana     http://localhost:3000  OTLP gRPC localhost:4317 / HTTP localhost:4318'
    Write-Host '(Puertos por defecto; se cambian en deploy/local/.env.)'
}

switch ($Command) {
    'up' { Start-Environment }
    'down' { Invoke-Compose down --remove-orphans }
    'reset' {
        if (-not $Force) {
            $answer = Read-Host 'Esto BORRA todos los datos locales (PostgreSQL, Redis, RabbitMQ, Keycloak, telemetría). ¿Continuar? (s/N)'
            if ($answer -notin @('s', 'S', 'si', 'sí', 'y', 'yes')) { Write-Host 'Cancelado.'; exit 1 }
        }
        Initialize-EnvFile
        Invoke-Compose down --volumes --remove-orphans
        Start-Environment
    }
    'logs' {
        Initialize-EnvFile
        if ($Service) { Invoke-Compose logs -f --tail 200 $Service } else { Invoke-Compose logs -f --tail 200 }
    }
    'status' {
        Initialize-EnvFile
        Invoke-Compose ps --format 'table {{.Service}}\t{{.Status}}\t{{.Ports}}'
    }
    default { Get-Help $PSCommandPath -Detailed }
}
