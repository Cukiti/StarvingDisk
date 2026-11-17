function Resolve-MakeAppx {
    param([string]$ExplicitPath = '')
    if ($ExplicitPath) {
        $resolved = [IO.Path]::GetFullPath($ExplicitPath)
        if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) { throw 'No existe el MakeAppx especificado.' }
        return $resolved
    }
    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $hostArchitecture = [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
    $candidate = Get-ChildItem -LiteralPath $sdkRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "$hostArchitecture\MakeAppx.exe" } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    if (-not $candidate) { throw 'MakeAppx no está disponible. Instala Windows SDK o solicita explícitamente -SkipMakeAppx para generar solo el layout.' }
    return $candidate
}
function New-ManifestNamespaceManager {
    param([xml]$Document)
    $manager = [System.Xml.XmlNamespaceManager]::new($Document.NameTable)
    $manager.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $manager.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
    $manager.AddNamespace('rescap', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities')
    return ,$manager
}
function Get-MsixLogoSizes {
    return @{ 'StoreLogo.png' = @(50, 50); 'Square44x44Logo.png' = @(44, 44); 'Square71x71Logo.png' = @(71, 71)
        'Square150x150Logo.png' = @(150, 150); 'Wide310x150Logo.png' = @(310, 150); 'SplashScreen.png' = @(620, 300) }
}
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'scripts\runtime-validation.ps1')

function Assert-MsixLayout {
    param([string]$Layout, [string]$Version, [string]$Architecture, [string]$MinimumWindows, [bool]$SelfContained)
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $Layout 'AppxManifest.xml') -Raw
    $ns = New-ManifestNamespaceManager -Document $manifest
    $identity = $manifest.SelectSingleNode('/f:Package/f:Identity', $ns)
    $application = $manifest.SelectSingleNode('/f:Package/f:Applications/f:Application', $ns)
    $family = $manifest.SelectSingleNode('/f:Package/f:Dependencies/f:TargetDeviceFamily', $ns)
    if ($identity.Name -ne 'LimpiaDescargas.Desktop' -or $identity.Publisher -ne 'CN=LimpiaDescargas-Dev' -or
        $identity.Version -ne $Version -or $identity.ProcessorArchitecture -ne $Architecture -or
        $application.Id -ne 'LimpiaDescargas' -or $application.Executable -ne 'StarvingDisk.exe' -or
        $application.EntryPoint -ne 'Windows.FullTrustApplication') { throw 'Identidad, versión, arquitectura o ejecutable MSIX incoherentes.' }
    if ($family.MinVersion -ne $MinimumWindows -or [version]$family.MaxVersionTested -lt [version]$MinimumWindows) { throw 'Windows mínimo del paquete no coincide con el proyecto.' }
    if (-not $manifest.SelectSingleNode('/f:Package/f:Capabilities/rescap:Capability[@Name="runFullTrust"]', $ns)) { throw 'Falta la capacidad de escritorio runFullTrust.' }
    if ($manifest.SelectSingleNode('//@ShowName')) { throw 'ShowName pertenece a otro esquema de mosaicos.' }
    foreach ($file in @('StarvingDisk.exe', 'StarvingDisk.dll', 'StarvingDisk.runtimeconfig.json', 'StarvingDisk.deps.json', 'Assets\app.ico')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Layout $file) -PathType Leaf)) { throw "Falta un archivo del programa: $file" }
    }
    foreach ($file in @('StarvingDisk.exe', 'StarvingDisk.dll')) {
        if ([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $Layout $file)).FileVersion -ne $Version) { throw "Versión binaria incompatible con el paquete: $file" }
    }
    if ($SelfContained) {
        foreach ($file in @('coreclr.dll', 'hostpolicy.dll', 'System.Private.CoreLib.dll', 'PresentationFramework.dll')) {
            if (-not (Test-Path -LiteralPath (Join-Path $Layout $file) -PathType Leaf)) { throw "Falta un componente del runtime: $file" }
        }
    }
    Assert-ProjectRuntime -Directory $Layout -SelfContained $SelfContained
    $stream = [IO.File]::OpenRead((Join-Path $Layout 'StarvingDisk.exe'))
    $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw 'El ejecutable no tiene cabecera MZ.' }
        $stream.Position = 0x3C; $peOffset = $reader.ReadInt32()
        if ($peOffset -lt 64 -or $peOffset -gt $stream.Length - 6) { throw 'Cabecera PE no válida.' }
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x4550) { throw 'Cabecera PE no válida.' }
        $expected = @{ 'x64' = 0x8664; 'x86' = 0x14c; 'arm64' = 0xaa64 }[$Architecture]
        if ($reader.ReadUInt16() -ne $expected) { throw 'La arquitectura PE difiere del manifiesto MSIX.' }
    } finally { $reader.Dispose(); $stream.Dispose() }
    Add-Type -AssemblyName System.Drawing
    foreach ($spec in (Get-MsixLogoSizes).GetEnumerator()) {
        $image = [System.Drawing.Image]::FromFile((Join-Path $Layout ('Images\' + $spec.Key)))
        try {
            if ($image.Width -ne $spec.Value[0] -or $image.Height -ne $spec.Value[1]) { throw "Dimensiones de logo incorrectas: $($spec.Key)" }
        } finally { $image.Dispose() }
    }
}
