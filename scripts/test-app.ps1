[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repoPath = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
$runPath = Join-Path $repoPath ('artifacts\tests\' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $runPath -Force | Out-Null
$results = [System.Collections.Generic.List[object]]::new()

function Invoke-Validation {
    param([string]$Name, [string[]]$Arguments)
    Write-Host "Comprobando: $Name"
    Invoke-ProjectDotnet @Arguments
    $code = $LASTEXITCODE
    $results.Add([pscustomobject]@{ name = $Name; exitCode = $code })
    if ($code -ne 0) { throw "Falló '$Name' (código $code)." }
}

Push-Location -LiteralPath $repoPath
try {
    Invoke-Validation -Name 'Pruebas de servicios e integración' -Arguments @(
        'test', 'StarvingDisk.slnx', '-c', 'Release', '--nologo',
        '--logger', 'trx;LogFileName=tests.trx', '--results-directory', $runPath
    )
    Invoke-Validation -Name 'Compilación del verificador WPF' -Arguments @(
        'build', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--nologo'
    )
    Invoke-Validation -Name 'Permisos reducidos: escrituras denegadas con archivos aislados' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--security-probe'
    )
    Copy-Item -LiteralPath (Join-Path $repoPath 'tools\preview-data\security-probe.json') -Destination $runPath
    Invoke-Validation -Name 'AppContainer: lectura privada y red local con control positivo' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--appcontainer-probe'
    )
    Copy-Item -LiteralPath (Join-Path $repoPath 'tools\preview-data\appcontainer-probe.json') -Destination $runPath
    $recoveryReportId = [Guid]::NewGuid().ToString('N')
    Invoke-Validation -Name 'AppContainer: recuperación tras terminar al propietario sin finally' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--container-recovery-probe', $recoveryReportId
    )
    Copy-Item -LiteralPath (Join-Path $repoPath "tools\preview-data\container-recovery-probe-$recoveryReportId.json") -Destination (Join-Path $runPath 'container-recovery-probe.json')
    $resourceReportId = [Guid]::NewGuid().ToString('N')
    Invoke-Validation -Name 'AppContainer: agotamiento real acotado de memoria y CPU' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--resource-limit-probe', $resourceReportId
    )
    Copy-Item -LiteralPath (Join-Path $repoPath "tools\preview-data\resource-limit-probe-$resourceReportId.json") -Destination (Join-Path $runPath 'resource-limit-probe.json')
    $failureReportId = [Guid]::NewGuid().ToString('N')
    Invoke-Validation -Name 'Fallos fatales en subprocesos: Dispatcher, hilo, arranque y Windows Forms sin continuar operaciones' -Arguments @(
        'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--fatal-failure-probe', $failureReportId
    )
    Copy-Item -LiteralPath (Join-Path $repoPath "tools\preview-data\fatal-failure-probe-$failureReportId.json") -Destination (Join-Path $runPath 'fatal-failure-probe.json')
    $probeBase = [IO.Path]::GetFullPath((Join-Path $repoPath 'tools\preview-data'))
    $probePath = [IO.Path]::GetFullPath((Join-Path $probeBase ([Guid]::NewGuid().ToString('N'))))
    if (-not $probePath.StartsWith($probeBase + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'La carpeta aislada de recuperación salió de su ubicación prevista.'
    }
    $probeOwned = $false
    try {
        foreach ($phase in @('prepare', 'review', 'restore')) {
            Invoke-Validation -Name "Diario en un proceso nuevo: $phase" -Arguments @(
                'run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--journal-probe', $phase, $probePath
            )
            if ($phase -eq 'prepare') { $probeOwned = $true }
        }
    }
    finally {
        # The absolute, GUID-named target was checked above and is exclusively a test fixture.
        if ($probeOwned -and (Test-Path -LiteralPath $probePath)) { Remove-Item -LiteralPath $probePath -Recurse -Force }
    }
    foreach ($scene in @('overview', 'map', 'review')) {
        $arguments = @('run', '--project', 'tools/StarvingDisk.UiPreview', '-c', 'Release', '--no-build', '--', '--verify')
        if ($scene -ne 'map') { $arguments += "--$scene" }
        Invoke-Validation -Name "Interfaz sin ventanas: $scene, claro y oscuro" -Arguments $arguments
        Copy-Item -LiteralPath (Join-Path $repoPath 'tools\preview-data\bindings.log') -Destination (Join-Path $runPath "$scene-bindings.log")
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\$scene-$theme.png") -Destination $runPath
        }
    }
    foreach ($name in @('confirmation-dark', 'confirmation-light', 'operation-report-dark', 'operation-report-light', 'history-dark', 'history-light', 'recovery-dark', 'recovery-light', 'recovery-pending-dark', 'recovery-pending-light')) {
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\$name.png") -Destination $runPath
    }
    foreach ($kind in @('text', 'image', 'hover')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\preview-$kind-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('text', 'image', 'compact', 'unavailable', 'verified', 'different', 'reading', 'cancelled', 'external', 'external-unavailable')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\duplicates-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('first', 'changes', 'partial', 'unchanged', 'inspector')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\changes-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('first', 'changes', 'search', 'filtered-empty', 'unchanged')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\changes-review-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('saved', 'invalid', 'empty', 'unavailable', 'choose')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\baselines-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('off', 'watching', 'pending', 'incomplete', 'interrupted', 'reconnected')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\activity-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($state in @('collapsed', 'folders', 'coverage', 'empty')) {
        foreach ($theme in @('dark', 'light')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\overview-details-$state-$theme.png") -Destination $runPath
        }
    }
    foreach ($theme in @('dark', 'light')) {
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\unavailable-recycle-$theme.png") -Destination $runPath
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\local-organization-$theme.png") -Destination $runPath
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\applications-$theme.png") -Destination $runPath
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\file-dates-$theme.png") -Destination $runPath
        Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\settings-save-failed-$theme.png") -Destination $runPath
        foreach ($state in @('normal','compact','blocked','confirmation')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\manual-trash-$state-$theme.png") -Destination $runPath
        }
        foreach ($state in @('review','partial','recycled','failed')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\outcome-$state-$theme.png") -Destination $runPath
        }
        foreach ($state in @('unavailable','review','discarded','restored')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\settings-recovery-$state-$theme.png") -Destination $runPath
        }
        foreach ($size in @('normal','compact')) {
            Copy-Item -LiteralPath (Join-Path $repoPath "arte\previews\windows-folders-$size-$theme.png") -Destination $runPath
        }
    }
    Copy-Item -LiteralPath (Join-Path $repoPath 'arte\previews\inventory-folder-review.png') -Destination $runPath
    Write-Host "Validación completada sin abrir ventanas. Resultados: $runPath"
}
catch {
    $results.Add([pscustomobject]@{ name='Fallo de validación de aplicación'; exitCode=1; message=$_.Exception.Message })
    throw
}
finally {
    ConvertTo-Json -InputObject @($results.ToArray()) -Depth 3 | Set-Content -LiteralPath (Join-Path $runPath 'validation.json') -Encoding UTF8
    Pop-Location
}
