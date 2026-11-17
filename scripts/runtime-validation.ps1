function Assert-ProjectRuntime {
    param([string]$Directory, [bool]$SelfContained)
    $runtimeRepo = Split-Path -Parent $PSScriptRoot
    $runtimePin = Get-Content -LiteralPath (Join-Path $runtimeRepo 'eng\dotnet-sdk.json') -Raw | ConvertFrom-Json
    $options = (Get-Content -LiteralPath (Join-Path $Directory 'StarvingDisk.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
    $frameworks = if ($SelfContained) { @($options.includedFrameworks) } else { @($options.frameworks) }
    if ($options.tfm -ne 'net10.0' -or $frameworks.Count -ne 2) { throw 'Runtime publicado no coincide con el TFM o los dos frameworks esperados.' }
    foreach ($name in @('Microsoft.NETCore.App', 'Microsoft.WindowsDesktop.App')) {
        $matching = @($frameworks | Where-Object name -eq $name)
        if ($matching.Count -ne 1 -or $matching[0].version -ne $runtimePin.runtimeVersion) { throw 'Runtime publicado no coincide con el parche fijado.' }
    }
    if ($SelfContained) {
        foreach ($name in @('coreclr.dll', 'System.Private.CoreLib.dll', 'PresentationFramework.dll')) {
            $component = Join-Path $Directory $name
            if (-not (Test-Path -LiteralPath $component -PathType Leaf)) { throw "Falta un componente del runtime: $name" }
            $product = [Diagnostics.FileVersionInfo]::GetVersionInfo($component).ProductVersion
            $matchesPin = if ($name -eq 'coreclr.dll') { $product -eq $runtimePin.coreClrProductVersion }
                else { $product -match ('^' + [regex]::Escape($runtimePin.runtimeVersion) + '(?:-servicing\.\d+\.\d+)?(?:\+|$)') }
            if (-not $matchesPin) {
                throw "El componente del runtime no coincide con el parche fijado: $name"
            }
        }
    }
}
