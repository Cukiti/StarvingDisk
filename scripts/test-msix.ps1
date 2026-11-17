[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoPath = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
$runPath = Join-Path $repoPath ('artifacts\tests\msix-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $runPath | Out-Null
. (Join-Path $repoPath 'packaging\msix-tools.ps1')
$packScript = Join-Path $repoPath 'packaging\pack-msix.ps1'
$results = [System.Collections.Generic.List[object]]::new()
function Add-Passed([string]$Name) { $results.Add([pscustomobject]@{ name = $Name; exitCode = 0 }) }
function Assert-Rejected {
    param([string]$Name, [scriptblock]$Check, [string]$ExpectedMessage)
    $rejected = $false
    try { & $Check | Out-Null }
    catch {
        if ($_.Exception.Message -notlike $ExpectedMessage) { throw }
        $rejected = $true
    }
    if (-not $rejected) { throw "No se rechazó el caso: $Name" }
    Add-Passed $Name
}
function Invoke-DotnetCheck {
    param([string]$Name, [string[]]$Arguments)
    Invoke-ProjectDotnet @Arguments
    $code = $LASTEXITCODE
    $results.Add([pscustomobject]@{ name = $Name; exitCode = $code })
    if ($code -ne 0) { throw "Falló $Name" }
}
function Assert-PayloadHashes {
    param([string]$Original, [string]$Extracted)
    $hashes = foreach ($file in Get-ChildItem -LiteralPath $Original -File -Recurse) {
        $relative = [IO.Path]::GetRelativePath($Original, $file.FullName)
        $destination = Join-Path $Extracted $relative
        if (-not (Test-Path -LiteralPath $destination -PathType Leaf)) { throw "Falta un archivo tras desempaquetar: $relative" }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne $hash) { throw "El paquete cambió contenido de: $relative" }
        [pscustomobject]@{ path = $relative; sha256 = $hash }
    }
    ConvertTo-Json -InputObject @($hashes) -Depth 3 | Set-Content -LiteralPath (Join-Path $runPath 'payload-sha256.json') -Encoding UTF8
}

Push-Location -LiteralPath $repoPath
try {
    Write-Host 'Comprobando guardas de empaquetado sin publicar ni borrar salidas existentes.'
    $existing = Join-Path $runPath 'existing-output'
    New-Item -ItemType Directory -Path $existing | Out-Null
    $marker = Join-Path $existing 'keep.txt'
    Set-Content -LiteralPath $marker -Value 'Conservar este artefacto' -NoNewline
    Assert-Rejected -Name 'Salida existente rechazada sin borrar contenido' -ExpectedMessage '*salida ya existe*' -Check {
        & $packScript -OutputDirectory $existing
    }
    if ((Get-Content -LiteralPath $marker -Raw) -ne 'Conservar este artefacto') { throw 'Se alteró una salida anterior.' }
    $outside = Join-Path $repoPath ('msix-output-not-allowed-' + [Guid]::NewGuid().ToString('N'))
    Assert-Rejected -Name 'Salida fuera de artifacts rechazada' -ExpectedMessage '*salida debe estar dentro*' -Check {
        & $packScript -OutputDirectory $outside
    }
    if (Test-Path -LiteralPath $outside) { throw 'Se creó una salida fuera de artifacts.' }
    Assert-Rejected -Name 'SDK inexistente produce error sin éxito aparente' -ExpectedMessage '*No existe el MakeAppx*' -Check {
        & $packScript -OutputDirectory (Join-Path $runPath 'missing-tool-output') -MakeAppxPath (Join-Path $runPath 'missing-MakeAppx.exe')
    }
    Assert-Rejected -Name 'Firma incompatible con omitir paquete rechazada' -ExpectedMessage '*No se puede firmar*' -Check {
        & $packScript -SkipMakeAppx -SignDev
    }
    Invoke-DotnetCheck -Name 'Compilar comprobador fuera de pantalla' -Arguments @('build', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--nologo')
    Write-Host 'Publicando y creando MSIX sin firma, con runtime incluido por defecto.'
    $package = & $packScript -OutputDirectory (Join-Path $runPath 'package') -Runtime 'win-x64'
    if ($package.status -ne 'unsigned_package' -or -not $package.selfContained -or $package.installed -or $package.productionCertified) { throw 'El informe no identifica una salida de prueba autocontenida y sin firma.' }
    Add-Passed 'MakeAppx pack con validación completa y runtime incluido'
    $makeAppx = Resolve-MakeAppx
    $unpacked = Join-Path $runPath 'unpacked'
    & $makeAppx unpack /p $package.packagePath /d $unpacked /o *> (Join-Path $runPath 'makeappx-unpack.log')
    if ($LASTEXITCODE -ne 0) { throw 'MakeAppx no pudo leer el paquete recién creado.' }
    Add-Passed 'MakeAppx unpack del MSIX generado'
    if (Test-Path -LiteralPath (Join-Path $unpacked 'AppxSignature.p7x')) { throw 'Esta comprobación no debe firmar paquetes.' }
    $layoutArgs = @{ Layout = $unpacked; Version = $package.version; Architecture = $package.architecture; MinimumWindows = $package.minimumWindows; SelfContained = $true }
    Assert-MsixLayout @layoutArgs
    Add-Passed 'Identidad histórica, versión, PE, Windows mínimo, recursos y runtime presentes'
    Assert-PayloadHashes -Original $package.layoutDirectory -Extracted $unpacked
    Add-Passed 'SHA256 de todos los archivos del layout conserva contenido'
    $runtimeConfigPath = Join-Path $unpacked 'StarvingDisk.runtimeconfig.json'
    $runtimeConfigBytes = [IO.File]::ReadAllBytes($runtimeConfigPath)
    try {
        $badRuntime = Get-Content -LiteralPath $runtimeConfigPath -Raw | ConvertFrom-Json
        foreach ($framework in $badRuntime.runtimeOptions.includedFrameworks) { $framework.version = '10.0.8' }
        $badRuntime | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $runtimeConfigPath -Encoding utf8
        Assert-Rejected -Name 'Runtime de parche antiguo rechazado' -ExpectedMessage '*Runtime publicado no coincide con el parche*' -Check { Assert-MsixLayout @layoutArgs }
    } finally { [IO.File]::WriteAllBytes($runtimeConfigPath, $runtimeConfigBytes) }
    $coreClrPath = Join-Path $unpacked 'coreclr.dll'
    $coreClrOriginal = Join-Path $runPath 'coreclr-original.dll'
    Copy-Item -LiteralPath $coreClrPath -Destination $coreClrOriginal
    try {
        Copy-Item -LiteralPath (Join-Path $unpacked 'StarvingDisk.dll') -Destination $coreClrPath -Force
        Assert-Rejected -Name 'RuntimeConfig correcto con componente binario incompatible rechazado' -ExpectedMessage '*componente del runtime no coincide*' -Check { Assert-MsixLayout @layoutArgs }
    } finally { Copy-Item -LiteralPath $coreClrOriginal -Destination $coreClrPath -Force }
    try {
        $badRuntime = Get-Content -LiteralPath $runtimeConfigPath -Raw | ConvertFrom-Json
        $badRuntime.runtimeOptions.tfm = 'net9.0'
        $badRuntime | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $runtimeConfigPath -Encoding utf8
        Assert-Rejected -Name 'TFM de rama anterior rechazado' -ExpectedMessage '*Runtime publicado no coincide con el TFM*' -Check { Assert-MsixLayout @layoutArgs }
    } finally { [IO.File]::WriteAllBytes($runtimeConfigPath, $runtimeConfigBytes) }
    Invoke-DotnetCheck -Name 'Trabajador PNG/JPEG desde contenido desempaquetado' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--published-preview-probe', $unpacked
    )
    # Mutations below are restricted to this run's disposable unpacked copy and are always restored.
    $manifestPath = Join-Path $unpacked 'AppxManifest.xml'
    $manifestBytes = [IO.File]::ReadAllBytes($manifestPath)
    try {
        [xml]$badManifest = Get-Content -LiteralPath $manifestPath -Raw
        $ns = New-ManifestNamespaceManager -Document $badManifest
        $badManifest.SelectSingleNode('/f:Package/f:Identity', $ns).SetAttribute('ProcessorArchitecture', 'x86')
        $badManifest.Save($manifestPath)
        Assert-Rejected -Name 'PE x64 incompatible con manifiesto x86 rechazado' -ExpectedMessage '*arquitectura PE difiere*' -Check {
            Assert-MsixLayout -Layout $unpacked -Version $package.version -Architecture 'x86' -MinimumWindows $package.minimumWindows -SelfContained $true
        }
    } finally { [IO.File]::WriteAllBytes($manifestPath, $manifestBytes) }
    try {
        [xml]$badManifest = Get-Content -LiteralPath $manifestPath -Raw
        $ns = New-ManifestNamespaceManager -Document $badManifest
        $badManifest.SelectSingleNode('/f:Package/f:Identity', $ns).SetAttribute('Version', '3.0.0.0')
        $badManifest.Save($manifestPath)
        Assert-Rejected -Name 'Versión MSIX distinta de los binarios rechazada' -ExpectedMessage '*Versión binaria incompatible*' -Check {
            Assert-MsixLayout -Layout $unpacked -Version '3.0.0.0' -Architecture $package.architecture -MinimumWindows $package.minimumWindows -SelfContained $true
        }
    } finally { [IO.File]::WriteAllBytes($manifestPath, $manifestBytes) }
    $runtimeFile = Join-Path $unpacked 'coreclr.dll'
    $runtimeBackup = Join-Path $runPath 'coreclr.backup'
    Move-Item -LiteralPath $runtimeFile -Destination $runtimeBackup
    try {
        Assert-Rejected -Name 'Runtime incompleto rechazado' -ExpectedMessage '*Falta un componente del runtime*' -Check { Assert-MsixLayout @layoutArgs }
    } finally { Move-Item -LiteralPath $runtimeBackup -Destination $runtimeFile }
    $smallLogo = Join-Path $unpacked 'Images\Square71x71Logo.png'
    $logoBytes = [IO.File]::ReadAllBytes($smallLogo)
    try {
        Copy-Item -LiteralPath (Join-Path $unpacked 'Images\Square44x44Logo.png') -Destination $smallLogo -Force
        Assert-Rejected -Name 'Logo 44 usado para mosaico 71 rechazado' -ExpectedMessage '*Dimensiones de logo incorrectas*' -Check { Assert-MsixLayout @layoutArgs }
    } finally { [IO.File]::WriteAllBytes($smallLogo, $logoBytes) }
    Assert-MsixLayout @layoutArgs
    Assert-PayloadHashes -Original $package.layoutDirectory -Extracted $unpacked
    Add-Passed 'Archivos de pruebas negativas restaurados y hashes verificados'
    Write-Host "MSIX comprobado sin firma, instalación ni ventanas. Resultados: $runPath"
}
catch {
    $results.Add([pscustomobject]@{ name = 'Fallo de validación MSIX'; exitCode = 1; message = $_.Exception.Message })
    throw
}
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 3 | Set-Content -LiteralPath (Join-Path $runPath 'validation.json') -Encoding UTF8
    Pop-Location
}
