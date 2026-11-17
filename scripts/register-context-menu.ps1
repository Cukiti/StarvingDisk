# Registra el menú contextual usando el exe publicado o de debug.
param(
    [string]$ExePath
)

$ErrorActionPreference = "Stop"

if (-not $ExePath) {
    $candidates = @(
        Join-Path $PSScriptRoot "..\StarvingDisk\bin\Debug\net10.0-windows10.0.22621.0\StarvingDisk.exe"
        Join-Path $PSScriptRoot "..\StarvingDisk\bin\Release\net10.0-windows10.0.22621.0\StarvingDisk.exe"
        Join-Path $PSScriptRoot "..\artifacts\publish\win-x64\StarvingDisk.exe"
    )
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $ExePath -or -not (Test-Path $ExePath)) {
    throw "No se encontró StarvingDisk.exe. Compila o pasa -ExePath."
}

$ExePath = (Resolve-Path $ExePath).Path
& $ExePath --register-context-menu --quiet
Write-Host "Registrado: $ExePath"
Write-Host "Clic derecho en una carpeta → «Organizar con StarvingDisk»"
Write-Host "Escanea al abrir · vista previa · 100% local"
