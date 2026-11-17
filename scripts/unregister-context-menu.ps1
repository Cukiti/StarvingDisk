param([string]$ExePath)

$ErrorActionPreference = "Stop"

if (-not $ExePath) {
    $candidates = @(
        Join-Path $PSScriptRoot "..\StarvingDisk\bin\Debug\net10.0-windows10.0.22621.0\StarvingDisk.exe"
        Join-Path $PSScriptRoot "..\artifacts\publish\win-x64\StarvingDisk.exe"
    )
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $ExePath -or -not (Test-Path $ExePath)) {
    throw "No se encontró StarvingDisk.exe"
}

& $ExePath --unregister-context-menu --quiet
Write-Host "Menú contextual eliminado."
