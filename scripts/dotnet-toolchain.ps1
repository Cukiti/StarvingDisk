function Resolve-ProjectDotnet {
    $toolchainRepo = Split-Path -Parent $PSScriptRoot
    $toolchainPin = Get-Content -LiteralPath (Join-Path $toolchainRepo 'eng\dotnet-sdk.json') -Raw | ConvertFrom-Json
    $localHost = Join-Path $toolchainRepo ".tools\dotnet-$($toolchainPin.version)\dotnet.exe"
    if (Test-Path -LiteralPath $localHost -PathType Leaf) { return $localHost }
    $systemHost = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($systemHost) {
        $availableSdks = & $systemHost.Source --list-sdks
        if ($availableSdks | Where-Object { $_ -match ('^' + [regex]::Escape($toolchainPin.version) + ' \[') }) { return $systemHost.Source }
    }
    throw 'Falta el SDK fijado. Ejecuta .\scripts\bootstrap-dotnet.ps1; solo prepara una copia local verificada del SDK.'
}

function Invoke-ProjectDotnet {
    $projectHost = Resolve-ProjectDotnet
    $previousRoot = $env:DOTNET_ROOT
    $previousX64 = $env:DOTNET_ROOT_X64
    $previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
    $previousCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
    try {
        $env:DOTNET_ROOT = Split-Path -Parent $projectHost
        $env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        & $projectHost @args
        $projectExitCode = $LASTEXITCODE
    }
    finally {
        $env:DOTNET_ROOT = $previousRoot
        $env:DOTNET_ROOT_X64 = $previousX64
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
        $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $previousCertificate
    }
    $global:LASTEXITCODE = $projectExitCode
}
