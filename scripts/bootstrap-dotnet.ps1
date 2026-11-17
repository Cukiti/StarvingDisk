[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$bootstrapRepo = Split-Path -Parent $PSScriptRoot
$pin = Get-Content -LiteralPath (Join-Path $bootstrapRepo 'eng\dotnet-sdk.json') -Raw | ConvertFrom-Json
$sdkPin = (Get-Content -LiteralPath (Join-Path $bootstrapRepo 'global.json') -Raw | ConvertFrom-Json).sdk.version
if ($pin.version -ne $sdkPin -or $pin.sha512 -notmatch '^[a-fA-F0-9]{128}$' -or
    $pin.url -ne "https://builds.dotnet.microsoft.com/dotnet/Sdk/$sdkPin/dotnet-sdk-$sdkPin-win-x64.zip") { throw 'La fijación del SDK no es válida.' }
$toolRoot = [IO.Path]::GetFullPath((Join-Path $bootstrapRepo '.tools'))
$destination = [IO.Path]::GetFullPath((Join-Path $toolRoot "dotnet-$sdkPin"))
if ([IO.Path]::GetDirectoryName($destination) -ne $toolRoot) { throw 'El SDK salió de su carpeta local.' }
if (Test-Path -LiteralPath $destination) {
    if (-not (Test-Path -LiteralPath (Join-Path $destination 'sdk-verified.json'))) { throw 'La carpeta del SDK ya existe sin recibo. Se conserva; revisa esa carpeta antes de reintentar.' }
    $receipt = Get-Content -LiteralPath (Join-Path $destination 'sdk-verified.json') -Raw | ConvertFrom-Json
    if ($receipt.version -ne $sdkPin -or $receipt.runtime -ne $pin.runtimeVersion -or $receipt.sha512 -ne $pin.sha512) { throw 'El recibo del SDK local no coincide con la fijación actual.' }
    Write-Host "SDK local ya preparado: $destination"
    return
}
New-Item -ItemType Directory -Path $toolRoot -Force | Out-Null
$archive = Join-Path $toolRoot "dotnet-sdk-$sdkPin-win-x64.zip"
if (-not (Test-Path -LiteralPath $archive)) {
    Write-Host "Descargando SDK $sdkPin desde Microsoft; sin instalador ni cambios de PATH."
    Invoke-WebRequest -Uri $pin.url -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ne $pin.sha512) { throw 'No coincide SHA512. No se extrae ni ejecuta el archivo descargado.' }
$staging = [IO.Path]::GetFullPath((Join-Path $toolRoot ('sdk-staging-' + [Guid]::NewGuid().ToString('N'))))
if ([IO.Path]::GetDirectoryName($staging) -ne $toolRoot) { throw 'La preparación salió de su carpeta local.' }
Expand-Archive -LiteralPath $archive -DestinationPath $staging
# AppContainer workers must be able to read only the public host/runtime code, as with Program Files runtimes.
# No permissions are granted to source documents, caches, NuGet credentials, or the user's profile.
foreach ($codePath in @($staging, (Join-Path $staging 'host'), (Join-Path $staging 'shared'))) {
    $acl = Get-Acl -LiteralPath $codePath
    $inheritance = if ($codePath -eq $staging) { [System.Security.AccessControl.InheritanceFlags]::None } else { [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit' }
    $rule = [System.Security.AccessControl.FileSystemAccessRule]::new([System.Security.Principal.SecurityIdentifier]::new('S-1-15-2-1'),
        [System.Security.AccessControl.FileSystemRights]::ReadAndExecute, $inheritance, [System.Security.AccessControl.PropagationFlags]::None,
        [System.Security.AccessControl.AccessControlType]::Allow)
    $acl.AddAccessRule($rule)
    Set-Acl -LiteralPath $codePath -AclObject $acl
}
$sdkInfo = @(& (Join-Path $staging 'dotnet.exe') --list-sdks)
$runtimeInfo = @(& (Join-Path $staging 'dotnet.exe') --list-runtimes)
if (-not ($sdkInfo | Where-Object { $_ -match ('^' + [regex]::Escape($sdkPin) + ' \[') }) -or
    -not ($runtimeInfo | Where-Object { $_ -match ('^Microsoft.WindowsDesktop.App ' + [regex]::Escape($pin.runtimeVersion) + ' \[') })) {
    throw 'El archivo verificado no contiene el SDK y Desktop Runtime fijados.'
}
@{ version=$sdkPin; runtime=$pin.runtimeVersion; sha512=$pin.sha512; source=$pin.url } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $staging 'sdk-verified.json') -Encoding utf8
# Both absolute paths are immediate children of the workspace-owned .tools root, checked above.
Move-Item -LiteralPath $staging -Destination $destination
Write-Host "SDK verificado y preparado en $destination. Usa .\scripts\dotnet.ps1."
