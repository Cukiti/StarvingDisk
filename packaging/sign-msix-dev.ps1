<#
.SYNOPSIS
  Crea un certificado de desarrollo (si falta), firma un .msix y lo confía en el usuario actual.

.DESCRIPTION
  Flujo de prueba local (NO usar en producción pública):
  1) Certificado autofirmado CN=LimpiaDescargas-Dev
  2) Export PFX + instalar en TrustedPeople (CurrentUser)
  3) signtool sign del paquete MSIX

  Requiere: Windows SDK (signtool) y, idealmente, un .msix generado con pack-msix.ps1
#>

param(
    [string]$MsixPath = "",
    [string]$CertDir = "",
    [string]$Password = "LimpiaDev-LocalOnly-ChangeMe",
    [switch]$SkipTrust
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

if (-not $CertDir) {
    $CertDir = Join-Path $root "artifacts\certs"
}
New-Item -ItemType Directory -Force -Path $CertDir | Out-Null

$cerPath = Join-Path $CertDir "StarvingDisk-Dev.cer"
$pfxPath = Join-Path $CertDir "StarvingDisk-Dev.pfx"

function Find-SignTool {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.26100.0\x64\signtool.exe",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.22621.0\x64\signtool.exe",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.19041.0\x64\signtool.exe",
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin\x64\signtool.exe"
    ) | Where-Object { Test-Path $_ }
    if ($candidates) { return $candidates[0] }

    $found = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($found) { return $found.FullName }
    return $null
}

Write-Host "==> Certificado de desarrollo"
$existing = Get-ChildItem Cert:\CurrentUser\My -ErrorAction SilentlyContinue |
    Where-Object { $_.Subject -eq "CN=LimpiaDescargas-Dev" -and $_.HasPrivateKey } |
    Select-Object -First 1

if (-not $existing) {
    Write-Host "Creando certificado autofirmado CN=LimpiaDescargas-Dev ..."
    $existing = New-SelfSignedCertificate `
        -Type Custom `
        -Subject "CN=LimpiaDescargas-Dev" `
        -KeyUsage DigitalSignature `
        -FriendlyName "StarvingDisk Dev Code Signing" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}") `
        -KeyExportPolicy Exportable `
        -KeySpec Signature `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(2)
}

if (-not (Test-Path $pfxPath)) {
    Write-Host "Exportando PFX → $pfxPath"
    $secure = ConvertTo-SecureString -String $Password -Force -AsPlainText
    Export-PfxCertificate -Cert $existing -FilePath $pfxPath -Password $secure | Out-Null
    Export-Certificate -Cert $existing -FilePath $cerPath | Out-Null
}

if (-not $SkipTrust) {
    Write-Host "Confiando certificado en CurrentUser\TrustedPeople ..."
    Import-Certificate -FilePath $cerPath -CertStoreLocation "Cert:\CurrentUser\TrustedPeople" | Out-Null
}

if (-not $MsixPath) {
    $MsixPath = Get-ChildItem (Join-Path $root "artifacts\*.msix") -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

if (-not $MsixPath -or -not (Test-Path $MsixPath)) {
    Write-Warning "No hay .msix. Genera uno con: .\packaging\pack-msix.ps1"
    Write-Host "Cert listo: $pfxPath"
    exit 0
}

$signtool = Find-SignTool
if (-not $signtool) {
    throw "signtool.exe no encontrado. Instala Windows SDK."
}

Write-Host "==> Firmando $MsixPath"
& $signtool sign /fd SHA256 /a /f $pfxPath /p $Password /td SHA256 /tr http://timestamp.digicert.com $MsixPath
if ($LASTEXITCODE -ne 0) {
    Write-Warning "Timestamp falló; reintentando sin timestamp..."
    & $signtool sign /fd SHA256 /a /f $pfxPath /p $Password $MsixPath
    if ($LASTEXITCODE -ne 0) { throw "signtool falló" }
}

Write-Host ""
Write-Host "========================================"
Write-Host " Firmado OK (DEV): $MsixPath"
Write-Host " Instalar: Add-AppxPackage -Path `"$MsixPath`""
Write-Host " StarvingDisk · Organizar en un clic · 100% local"
Write-Host " QA: Escanear > Organizar (Ctrl+O) > Ver resultado > Deshacer"
Write-Host " Produccion: usa certificado real y Publisher del manifiesto"
Write-Host "========================================"
