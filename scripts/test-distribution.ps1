[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoPath = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
. (Join-Path $PSScriptRoot 'runtime-validation.ps1')
$runPath = Join-Path $repoPath ('artifacts\tests\distribution-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $runPath -Force | Out-Null
$results = [System.Collections.Generic.List[object]]::new()
function Invoke-Check {
    param([string]$Name, [string[]]$Arguments)
    Write-Host "Comprobando distribución: $Name"
    Invoke-ProjectDotnet @Arguments
    $code = $LASTEXITCODE
    $results.Add([pscustomobject]@{ name = $Name; exitCode = $code })
    if ($code -ne 0) { throw "Falló '$Name' (código $code)." }
}
Push-Location -LiteralPath $repoPath
try {
    Invoke-Check -Name 'Compilar comprobador sin ventanas' -Arguments @('build', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--nologo')
    foreach ($kind in @('framework-dependent', 'self-contained')) {
        $publishPath = Join-Path $runPath $kind
        $selfContained = if ($kind -eq 'self-contained') { 'true' } else { 'false' }
        Invoke-Check -Name "Publicar win-x64: $kind" -Arguments @(
            'publish', 'StarvingDisk/StarvingDisk.csproj', '-c', 'Release', '-r', 'win-x64',
            '--self-contained', $selfContained, '-p:PublishSingleFile=false', '-o', $publishPath, '--nologo'
        )
        Assert-ProjectRuntime -Directory $publishPath -SelfContained ($kind -eq 'self-contained')
        $results.Add([pscustomobject]@{ name="Runtime y parche publicados: $kind"; exitCode=0 })
        Invoke-Check -Name "Decodificar con permisos reducidos desde publicación: $kind" -Arguments @(
            'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--published-preview-probe', $publishPath
        )
    }
    Write-Host "Distribuciones comprobadas sin abrir ventanas. Resultados: $runPath"
}
catch {
    $results.Add([pscustomobject]@{ name='Fallo de validación de distribución'; exitCode=1; message=$_.Exception.Message })
    throw
}
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 3 | Set-Content -LiteralPath (Join-Path $runPath 'validation.json') -Encoding UTF8
    Pop-Location
}
