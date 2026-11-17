<#
.SYNOPSIS
  Comprueba el paquete ya instalado para el usuario actual sin cambiar instalación, confianza o datos de la app.
.DESCRIPTION
  Valida el recibo de QA, firma y contenido instalado; prueba el trabajador desde su copia privada AppContainer.
  No activa la interfaz, no ejecuta operaciones de archivos personales y no certifica identidad de la app principal activada.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$InstallationInfo)
$ErrorActionPreference = 'Stop'
$installedRepo = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
. (Join-Path $installedRepo 'packaging\msix-tools.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$artifacts = [IO.Path]::GetFullPath((Join-Path $installedRepo 'artifacts'))
$receiptPath = [IO.Path]::GetFullPath($InstallationInfo)
if (-not $receiptPath.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    -not (Test-Path -LiteralPath $receiptPath -PathType Leaf) -or (Get-Item -LiteralPath $receiptPath).Length -gt 65536) {
    throw 'Se requiere un recibo de instalación local dentro de artifacts.'
}
$runPath = Join-Path $artifacts ('tests\installed-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $runPath | Out-Null
$results = [Collections.Generic.List[object]]::new()
function Add-InstalledCheck([string]$Name) { $results.Add([pscustomobject]@{ name=$Name; exitCode=0 }) }
Push-Location -LiteralPath $installedRepo
try {
    $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json
    $signingInfo = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $receiptPath) 'local-installer-info.json') -Raw | ConvertFrom-Json
    $sourcePackage = [IO.Path]::GetFullPath($signingInfo.packagePath)
    if (-not $receipt.installed -or $receipt.productionCertified -or
        $receipt.packageFamilyName -ne 'LimpiaDescargas.Desktop_fn8x50s92rzky' -or
        $receipt.signerThumbprint -ne $signingInfo.thumbprint -or $receipt.packageSha256 -ne $signingInfo.packageSha256 -or
        -not $sourcePackage.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
        (Get-FileHash -LiteralPath $sourcePackage -Algorithm SHA256).Hash -ne $receipt.packageSha256) {
        throw 'El recibo o el paquete firmado no corresponde a la copia de QA revisada.'
    }
    $package = @(Get-AppxPackage -Name 'LimpiaDescargas.Desktop' | Where-Object PackageFullName -eq $receipt.packageFullName)
    if ($package.Count -ne 1 -or $package[0].Publisher -ne 'CN=LimpiaDescargas-Dev' -or
        $package[0].Status.ToString() -ne 'Ok' -or $package[0].IsDevelopmentMode -or
        $package[0].Version.ToString() -ne $receipt.version) { throw 'El paquete no está registrado y válido para el usuario actual.' }
    $package = $package[0]
    $location = [IO.Path]::GetFullPath($package.InstallLocation)
    $windowsApps = [IO.Path]::GetFullPath((Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'WindowsApps'))
    if ([IO.Path]::GetDirectoryName($location) -ne $windowsApps -or [IO.Path]::GetFileName($location) -ne $package.PackageFullName -or
        $location -ne [IO.Path]::GetFullPath($receipt.installLocation)) { throw 'La ubicación no coincide con el registro y WindowsApps.' }
    Add-InstalledCheck 'Recibo revisado e identidad/versión/estado registrados para el usuario actual'
    $signature = Get-AuthenticodeSignature -LiteralPath $sourcePackage
    if ($signature.Status.ToString() -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $receipt.signerThumbprint -or
        -not (Test-Path -LiteralPath ('Cert:\LocalMachine\TrustedPeople\' + $receipt.signerThumbprint))) { throw 'Windows no valida al firmante autorizado.' }
    $signTool = Join-Path (Split-Path -Parent (Resolve-MakeAppx)) 'signtool.exe'
    $signatureLog = @(& $signTool verify /pa /v $sourcePackage 2>&1)
    $signatureCode = $LASTEXITCODE
    $signatureLog | Set-Content -LiteralPath (Join-Path $runPath 'signature-verification.log') -Encoding utf8
    if ($signatureCode -ne 0) { throw 'SignTool no validó el paquete firmado.' }
    Add-InstalledCheck 'Firma Authenticode, certificado autorizado y verificación de Windows'
    $zip = [IO.Compression.ZipFile]::OpenRead($sourcePackage)
    $hashes = [Collections.Generic.List[object]]::new()
    try {
        if ($zip.Entries.Count -gt 5000) { throw 'El paquete supera el límite de entradas.' }
        foreach ($entry in $zip.Entries) {
            if (-not $entry.Name -or $entry.FullName -in @('[Content_Types].xml','AppxBlockMap.xml','AppxSignature.p7x','AppxMetadata/CodeIntegrity.cat')) { continue }
            $relative = $entry.FullName.Replace('/', [IO.Path]::DirectorySeparatorChar)
            $target = [IO.Path]::GetFullPath((Join-Path $location $relative))
            if (-not $target.StartsWith($location + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
                -not (Test-Path -LiteralPath $target -PathType Leaf) -or (Get-Item -LiteralPath $target).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
                throw 'Un archivo esperado no está disponible dentro de la instalación.'
            }
            $stream = $entry.Open()
            try { $expectedHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) } finally { $stream.Dispose() }
            $installedHash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
            if ($expectedHash -ne $installedHash) { throw "El contenido instalado no coincide: $relative" }
            $hashes.Add([pscustomobject]@{ path=$relative; sha256=$installedHash })
        }
    } finally { $zip.Dispose() }
    if ($hashes.Count -ne $signingInfo.payloadFilesVerified) { throw 'El inventario no coincide con la preparación de firma.' }
    ConvertTo-Json -InputObject @($hashes.ToArray()) -Depth 3 | Set-Content -LiteralPath (Join-Path $runPath 'installed-payload-sha256.json') -Encoding utf8
    Add-InstalledCheck 'Todos los archivos instalados coinciden por SHA256 con el paquete firmado'
    Invoke-ProjectDotnet build tools/StarvingDisk.UiPreview -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el comprobador.' }
    Add-InstalledCheck 'Compilación del comprobador sin ventanas'
    foreach ($invalid in @((Join-Path $artifacts 'not-a-package'), 'LimpiaDescargas.Desktop_0.0.0.0_x64__fn8x50s92rzky')) {
        $rejected = @(Invoke-ProjectDotnet run --project tools/StarvingDisk.UiPreview -c Release --no-build -- --installed-preview-probe $invalid 2>&1)
        $rejectionCode = $LASTEXITCODE
        if ($rejectionCode -ne 2) { throw 'El comprobador no rechazó una ruta o identidad no registrada.' }
        Add-InstalledCheck 'Se rechaza una ruta o identidad no registrada sin abrir la interfaz'
    }
    $workerLog = @(Invoke-ProjectDotnet run --project tools/StarvingDisk.UiPreview -c Release --no-build -- --installed-preview-probe $package.PackageFullName 2>&1)
    $workerCode = $LASTEXITCODE
    $workerLog | Set-Content -LiteralPath (Join-Path $runPath 'installed-worker.log') -Encoding utf8
    if ($workerCode -ne 0) { $workerLog | Write-Host; throw 'El trabajador no pasó la prueba desde la instalación.' }
    Add-InstalledCheck 'PNG/JPEG desde código instalado: AppContainer, Job y píxeles reales'
    foreach ($item in $hashes) {
        if ((Get-FileHash -LiteralPath (Join-Path $location $item.path) -Algorithm SHA256).Hash -ne $item.sha256) { throw 'El contenido instalado cambió durante la comprobación.' }
    }
    Add-InstalledCheck 'Contenido de WindowsApps intacto después de probar el trabajador'
    $finalPackage = @(Get-AppxPackage -Name 'LimpiaDescargas.Desktop' | Where-Object PackageFullName -eq $receipt.packageFullName)
    if ($finalPackage.Count -ne 1 -or $finalPackage[0].Status.ToString() -ne 'Ok') { throw 'El registro cambió durante la prueba.' }
    $installedApplicationHash = (Get-FileHash -LiteralPath (Join-Path $location 'StarvingDisk.dll') -Algorithm SHA256).Hash
    $checkerApplicationHash = (Get-FileHash -LiteralPath (Join-Path $installedRepo 'tools\StarvingDisk.UiPreview\bin\Release\net10.0-windows10.0.22621.0\StarvingDisk.dll') -Algorithm SHA256).Hash
    [pscustomobject]@{ status='installed_payload_and_worker_verified'; packageFullName=$package.PackageFullName; installLocation=$location;
        version=$package.Version.ToString(); signerThumbprint=$receipt.signerThumbprint; payloadFiles=$hashes.Count;
        sourcePackage=$sourcePackage; sourceSha256=$receipt.packageSha256; workerRunsFromPrivateCodeCopy=$true;
        installedFilesModified=$false; trustStoreModified=$false; appInterfaceLaunched=$false; mainPackageActivationIdentityTested=$false;
        installedPackageUpdated=$false; installedApplicationSha256=$installedApplicationHash;
        checkerApplicationSha256=$checkerApplicationHash; applicationMatchesCurrentBuild=($installedApplicationHash -eq $checkerApplicationHash);
        productionCertified=$false;
        verifiedUtc=[DateTime]::UtcNow } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $runPath 'installed-verification.json') -Encoding utf8
    Write-Host "Instalación y trabajador comprobados sin abrir ventanas: $runPath"
}
catch { $results.Add([pscustomobject]@{ name='Fallo de comprobación instalada'; exitCode=1; message=$_.Exception.Message }); throw }
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 4 | Set-Content -LiteralPath (Join-Path $runPath 'validation.json') -Encoding utf8
    Pop-Location
}
