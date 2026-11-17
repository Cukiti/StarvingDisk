<#
.SYNOPSIS
  Publica y empaqueta una copia aislada de StarvingDisk, sin instalarla ni firmarla por defecto.
.DESCRIPTION
  Usa MakeAppx con validación completa. Cada ejecución conserva su propia salida bajo artifacts.
  Incluye el runtime por defecto. -SelfContained:$false requiere .NET Desktop Runtime en el equipo destino.
  -SkipMakeAppx solo prepara el layout; -SignDev invoca explícitamente el flujo existente de firma/confianza.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [ValidateSet('win-x64', 'win-x86', 'win-arm64')][string]$Runtime = 'win-x64',
    [switch]$SelfContained = $true,
    [switch]$SkipMakeAppx,
    [switch]$SignDev,
    [string]$OutputDirectory = '',
    [string]$MakeAppxPath = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $root 'scripts\dotnet-toolchain.ps1')
. (Join-Path $PSScriptRoot 'msix-tools.ps1')
if ($SignDev -and $SkipMakeAppx) { throw 'No se puede firmar cuando se omite crear el paquete.' }
$project = Join-Path $root 'StarvingDisk\StarvingDisk.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project -Raw
$appVersion = [string]($projectXml.Project.PropertyGroup.FileVersion | Where-Object { $_ } | Select-Object -First 1)
$target = [string]($projectXml.Project.PropertyGroup.TargetFramework | Where-Object { $_ } | Select-Object -First 1)
if ($appVersion -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $target -notmatch '-windows(\d+\.\d+\.\d+\.\d+)$') { throw 'No se pudo determinar versión o Windows mínimo del proyecto.' }
$minimumWindows = $Matches[1]
[xml]$nativeManifest = Get-Content -LiteralPath (Join-Path $root 'StarvingDisk\app.manifest') -Raw
if ($nativeManifest.SelectSingleNode("/*[local-name()='assembly']/*[local-name()='assemblyIdentity']").version -ne $appVersion) {
    throw 'La versión del manifiesto nativo no coincide con FileVersion del proyecto.'
}
$architecture = @{ 'win-x64' = 'x64'; 'win-x86' = 'x86'; 'win-arm64' = 'arm64' }[$Runtime]
$artifacts = [IO.Path]::GetFullPath((Join-Path $root 'artifacts'))
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $artifacts ('packages\' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (-not $output.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'La salida debe estar dentro de artifacts.' }
if (Test-Path -LiteralPath $output) { throw 'La salida ya existe. Usa un directorio nuevo para no mezclar ni borrar artefactos.' }
$makeAppx = if (-not $SkipMakeAppx) { Resolve-MakeAppx -ExplicitPath $MakeAppxPath } else { $null }
$publishDir = Join-Path $output 'publish'
$layoutDir = Join-Path $output 'layout'
$msixOut = Join-Path $output "StarvingDisk_${appVersion}_$Runtime.msix"
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
Write-Host "Publicando $appVersion para $Runtime (runtime incluido: $([bool]$SelfContained))"
$pubArgs = @('publish', $project, '-c', $Configuration, '-r', $Runtime, '-o', $publishDir,
    '-p:PublishSingleFile=false', '-p:DebugType=None', '--self-contained', $SelfContained.ToString().ToLowerInvariant(), '--nologo')
Invoke-ProjectDotnet @pubArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Falló dotnet publish; no se creó un paquete válido.' }
New-Item -ItemType Directory -Path $layoutDir | Out-Null
Get-ChildItem -LiteralPath $publishDir | Copy-Item -Destination $layoutDir -Recurse
[xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw
$ns = New-ManifestNamespaceManager -Document $manifest
$identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
$identity.SetAttribute('Version', $appVersion)
$identity.SetAttribute('ProcessorArchitecture', $architecture)
$family = $manifest.SelectSingleNode('/f:Package/f:Dependencies/f:TargetDeviceFamily', $ns)
$family.SetAttribute('MinVersion', $minimumWindows)
if ([version]$family.MaxVersionTested -lt [version]$minimumWindows) { $family.SetAttribute('MaxVersionTested', $minimumWindows) }
$manifest.Save((Join-Path $layoutDir 'AppxManifest.xml'))

# Generate the required dimensions from the existing brand asset; no placeholder graphics.
Add-Type -AssemblyName System.Drawing
$brand = Join-Path $root 'StarvingDisk\Assets\app-256.png'
if (-not (Test-Path -LiteralPath $brand)) { throw 'Falta el recurso de marca app-256.png.' }
$images = Join-Path $layoutDir 'Images'
New-Item -ItemType Directory -Path $images -Force | Out-Null
$sourceImage = [System.Drawing.Image]::FromFile($brand)
try {
    foreach ($spec in (Get-MsixLogoSizes).GetEnumerator()) {
        $width, $height = $spec.Value
        $bitmap = [System.Drawing.Bitmap]::new($width, $height)
        try {
            $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
            try {
                $graphics.Clear([System.Drawing.Color]::FromArgb(7, 21, 37))
                $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                $scale = [Math]::Min($width / [double]$sourceImage.Width, $height / [double]$sourceImage.Height)
                $scaledWidth = [int]($sourceImage.Width * $scale); $scaledHeight = [int]($sourceImage.Height * $scale)
                $graphics.DrawImage($sourceImage, [int](($width - $scaledWidth) / 2), [int](($height - $scaledHeight) / 2), $scaledWidth, $scaledHeight)
            } finally { $graphics.Dispose() }
            $bitmap.Save((Join-Path $images $spec.Key), [System.Drawing.Imaging.ImageFormat]::Png)
        } finally { $bitmap.Dispose() }
    }
} finally { $sourceImage.Dispose() }
Assert-MsixLayout -Layout $layoutDir -Version $appVersion -Architecture $architecture -MinimumWindows $minimumWindows -SelfContained ([bool]$SelfContained)
$status = 'layout_only'
if (-not $SkipMakeAppx) {
    Write-Host 'Creando MSIX con validación del SDK (sin omitir validaciones).'
    $log = Join-Path $output 'makeappx-pack.log'
    & $makeAppx pack /d $layoutDir /p $msixOut /o *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $log -Tail 15 | Write-Host; throw "MakeAppx rechazó el paquete. Consulta $log" }
    $status = 'unsigned_package'
    if ($SignDev) {
        & (Join-Path $PSScriptRoot 'sign-msix-dev.ps1') -MsixPath $msixOut
        $status = 'development_signed_package'
    }
}
$report = [pscustomobject]@{
    status = $status; version = $appVersion; architecture = $architecture; minimumWindows = $minimumWindows
    selfContained = [bool]$SelfContained; identityName = $identity.Name; publisher = $identity.Publisher
    layoutDirectory = $layoutDir; packagePath = $(if ($SkipMakeAppx) { $null } else { $msixOut })
    packageSha256 = $(if ($SkipMakeAppx) { $null } else { (Get-FileHash -LiteralPath $msixOut -Algorithm SHA256).Hash })
    installed = $false; productionCertified = $false
}
$report | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $output 'package-info.json') -Encoding UTF8
Write-Host "Salida conservada: $output · $status · sin instalación"
$report
