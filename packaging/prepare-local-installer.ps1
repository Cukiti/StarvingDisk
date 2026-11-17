<#
.SYNOPSIS
  Prepara una copia MSIX firmada para QA y un certificado público, sin importar certificados ni instalar.
.DESCRIPTION
  No modifica la confianza de Windows. La clave de firma temporal no se conserva.
  El certificado autofirmado de prueba no es una identidad de producción.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$MsixPath,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$ExpectedSha256,
    [string]$OutputDirectory = ''
)
$ErrorActionPreference = 'Stop'
$signingRepo = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'msix-tools.ps1')
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $signingRepo 'artifacts'))
$source = [IO.Path]::GetFullPath($MsixPath)
if (-not $source.StartsWith($artifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    [IO.Path]::GetExtension($source) -ne '.msix' -or -not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Se requiere un MSIX existente dentro de artifacts.' }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $ExpectedSha256) { throw 'El paquete original no coincide con su huella revisada.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $artifactRoot ('local-installer\' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,8)) }
$output = [IO.Path]::GetFullPath($OutputDirectory)
if (-not $output.StartsWith($artifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $output)) {
    throw 'La salida debe ser nueva y estar dentro de artifacts; no se sobrescriben paquetes.'
}
$signTool = Join-Path (Split-Path -Parent (Resolve-MakeAppx)) 'signtool.exe'
if (-not (Test-Path -LiteralPath $signTool -PathType Leaf)) { throw 'No se encontró SignTool en el SDK.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security.Cryptography.Pkcs
function Get-PayloadHashes([string]$Path) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        if ($zip.Entries.Count -gt 5000) { throw 'El paquete supera el límite de entradas.' }
        foreach ($entry in $zip.Entries) {
            if (-not $entry.Name -or $entry.FullName -in @('[Content_Types].xml','AppxBlockMap.xml','AppxSignature.p7x','AppxMetadata/CodeIntegrity.cat')) { continue }
            $inputStream = $entry.Open()
            try { [pscustomobject]@{ path=$entry.FullName; sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputStream)) } }
            finally { $inputStream.Dispose() }
        }
    } finally { $zip.Dispose() }
}
$sourceZip = [IO.Compression.ZipFile]::OpenRead($source)
try {
    if ($sourceZip.GetEntry('AppxSignature.p7x')) { throw 'Se conserva el paquete ya firmado; este flujo requiere el original sin firma.' }
    $manifestReader = [IO.StreamReader]::new($sourceZip.GetEntry('AppxManifest.xml').Open())
    try { [xml]$manifest = $manifestReader.ReadToEnd() } finally { $manifestReader.Dispose() }
    $ns = New-ManifestNamespaceManager -Document $manifest
    $identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
    $publisher = $identity.GetAttribute('Publisher')
    if ($publisher -ne 'CN=LimpiaDescargas-Dev') { throw 'El Publisher no corresponde al entorno de QA revisado.' }
} finally { $sourceZip.Dispose() }
$payloadBefore = @(Get-PayloadHashes $source)
New-Item -ItemType Directory -Path $output | Out-Null
$privateDirectory = Join-Path $output ('private-key-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $privateDirectory | Out-Null
$keyAcl = [Security.AccessControl.DirectorySecurity]::new()
$keyAcl.SetAccessRuleProtection($true, $false)
foreach ($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User, [Security.Principal.SecurityIdentifier]::new('S-1-5-18'))) {
    $keyAcl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
}
Set-Acl -LiteralPath $privateDirectory -AclObject $keyAcl
$pfxPath = Join-Path $privateDirectory 'ephemeral-signing-key.pfx'
$certificatePath = Join-Path $output 'StarvingDisk-QA.cer'
$signedPath = Join-Path $output ('StarvingDisk_' + $identity.GetAttribute('Version') + '_win-x64-DEV.msix')
$rsa = [Security.Cryptography.RSA]::Create(3072)
$certificate = $null
try {
    $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new($publisher, $rsa,
        [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new('DigitalSignature',$true))
    $eku = [Security.Cryptography.OidCollection]::new()
    $eku.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3')) | Out-Null
    $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($eku,$true))
    $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-5), [DateTimeOffset]::UtcNow.AddDays(90))
    $keyPassword = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    [IO.File]::WriteAllBytes($pfxPath, $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$keyPassword))
    [IO.File]::WriteAllBytes($certificatePath, $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Cert))
    Copy-Item -LiteralPath $source -Destination $signedPath
    & $signTool sign /fd SHA256 /f $pfxPath /p $keyPassword $signedPath
    if ($LASTEXITCODE -ne 0) { throw 'SignTool no pudo firmar la copia de QA.' }
    $signedZip = [IO.Compression.ZipFile]::OpenRead($signedPath)
    try {
        $signatureStream = $signedZip.GetEntry('AppxSignature.p7x').Open()
        $signatureBytes = [IO.MemoryStream]::new()
        try { $signatureStream.CopyTo($signatureBytes); $signature = $signatureBytes.ToArray() }
        finally { $signatureStream.Dispose(); $signatureBytes.Dispose() }
        if ([Text.Encoding]::ASCII.GetString($signature,0,4) -ne 'PKCX') { throw 'La cabecera de firma MSIX no es válida.' }
        $cms = [Security.Cryptography.Pkcs.SignedCms]::new()
        $cms.Decode([byte[]]$signature[4..($signature.Length-1)])
        $cms.CheckSignature($true) # Cryptographic signature only. Does NOT assert Windows trusts this certificate.
        if ($cms.SignerInfos.Count -ne 1 -or $cms.SignerInfos[0].Certificate.Thumbprint -ne $certificate.Thumbprint) { throw 'El firmante no coincide con el certificado generado.' }
    } finally { $signedZip.Dispose() }
    $payloadAfter = @(Get-PayloadHashes $signedPath)
    if ($payloadBefore.Count -ne $payloadAfter.Count) { throw 'La firma cambió el inventario de archivos del programa.' }
    foreach ($entry in $payloadBefore) {
        $matching = @($payloadAfter | Where-Object path -eq $entry.path)
        if ($matching.Count -ne 1 -or $matching[0].sha256 -ne $entry.sha256) { throw 'La firma cambió el contenido del programa.' }
    }
    if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $ExpectedSha256) { throw 'El original no se conservó intacto.' }
    $report = [pscustomobject]@{
        status='development_signed_requires_explicit_certificate_trust'; packagePath=$signedPath
        packageSha256=(Get-FileHash -LiteralPath $signedPath -Algorithm SHA256).Hash
        sourcePath=$source; sourceSha256=$ExpectedSha256; sourcePreserved=$true; payloadFilesVerified=$payloadBefore.Count
        certificatePath=$certificatePath; subject=$certificate.Subject; thumbprint=$certificate.Thumbprint
        certificateSha256=(Get-FileHash -LiteralPath $certificatePath -Algorithm SHA256).Hash
        notBeforeUtc=$certificate.NotBefore.ToUniversalTime(); notAfterUtc=$certificate.NotAfter.ToUniversalTime()
        signatureCryptographicallyVerified=$true; chainTrusted=$false; trustStoreModified=$false
        proposedTrustStore='LocalMachine\TrustedPeople'; privateKeyRetained=$false; installed=$false; productionCertified=$false
    }
} finally {
    if (Test-Path -LiteralPath $pfxPath) { Remove-Item -LiteralPath $pfxPath -Force }
    $keyPassword = $null
    if ($certificate) { $certificate.Dispose() }
    $rsa.Dispose()
}
if (Test-Path -LiteralPath $pfxPath) { throw 'No se pudo retirar la clave temporal; no se declara completada la preparación.' }
$report | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $output 'local-installer-info.json') -Encoding utf8
Write-Host "Copia firmada de QA preparada. Windows aún necesita la confianza explícita del certificado. Informe: $output"
$report
