[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$auditRepo = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
. (Join-Path $PSScriptRoot 'dependency-audit.ps1')
$auditOutput = Join-Path $auditRepo ('artifacts\tests\dependencies-' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Path $auditOutput | Out-Null
$auditResults = [Collections.Generic.List[object]]::new()
Push-Location -LiteralPath $auditRepo
try {
    $fakeRoot = Join-Path $auditOutput 'rejected-sdk'
    foreach ($folder in @('scripts', 'eng', '.tools')) { New-Item -ItemType Directory -Path (Join-Path $fakeRoot $folder) -Force | Out-Null }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'bootstrap-dotnet.ps1') -Destination (Join-Path $fakeRoot 'scripts\bootstrap-dotnet.ps1')
    Copy-Item -LiteralPath (Join-Path $auditRepo 'global.json') -Destination (Join-Path $fakeRoot 'global.json')
    Copy-Item -LiteralPath (Join-Path $auditRepo 'eng\dotnet-sdk.json') -Destination (Join-Path $fakeRoot 'eng\dotnet-sdk.json')
    $sdkPin = Get-Content -LiteralPath (Join-Path $auditRepo 'eng\dotnet-sdk.json') -Raw | ConvertFrom-Json
    Set-Content -LiteralPath (Join-Path $fakeRoot ".tools\dotnet-sdk-$($sdkPin.version)-win-x64.zip") -Value 'Synthetic invalid archive; must never execute.'
    $hashRejected = $false
    try { & (Join-Path $fakeRoot 'scripts\bootstrap-dotnet.ps1') }
    catch { if ($_.Exception.Message -notlike '*No coincide SHA512*') { throw }; $hashRejected = $true }
    if (-not $hashRejected -or (Test-Path -LiteralPath (Join-Path $fakeRoot ".tools\dotnet-$($sdkPin.version)")) -or
        @(Get-ChildItem -LiteralPath (Join-Path $fakeRoot '.tools') -Directory).Count -ne 0) { throw 'El bootstrap no rechazó el archivo antes de extraerlo.' }
    $auditResults.Add(@{ name='SDK con SHA512 incorrecto rechazado antes de extraer o ejecutar'; exitCode=0 })
    $trackedEnvironment = @('DOTNET_ROOT', 'DOTNET_ROOT_X64', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_GENERATE_ASPNET_CERTIFICATE')
    $beforeEnvironment = @($trackedEnvironment | ForEach-Object { @{ name=$_; value=[Environment]::GetEnvironmentVariable($_) } }) | ConvertTo-Json
    $actualSdk = Invoke-ProjectDotnet --version
    $afterEnvironment = @($trackedEnvironment | ForEach-Object { @{ name=$_; value=[Environment]::GetEnvironmentVariable($_) } }) | ConvertTo-Json
    if ($LASTEXITCODE -ne 0 -or $actualSdk -ne $sdkPin.version -or $beforeEnvironment -ne $afterEnvironment) { throw 'El SDK o la restauración de su entorno no coinciden con el flujo fijado.' }
    $auditResults.Add(@{ name='SDK exacto y variables de entorno restauradas'; exitCode=0 })
    # A tooling exception must leave failed evidence, even before a native exit code exists.
    foreach ($checkScript in @('test-app.ps1', 'test-distribution.ps1')) {
        $failureRoot = Join-Path $auditOutput ('rejected-' + [IO.Path]::GetFileNameWithoutExtension($checkScript))
        foreach ($folder in @('scripts', 'eng')) { New-Item -ItemType Directory -Path (Join-Path $failureRoot $folder) -Force | Out-Null }
        foreach ($scriptName in @($checkScript, 'dotnet-toolchain.ps1', 'runtime-validation.ps1')) {
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot $scriptName) -Destination (Join-Path $failureRoot 'scripts')
        }
        '{"version":"0.0.0"}' | Set-Content -LiteralPath (Join-Path $failureRoot 'eng\dotnet-sdk.json') -Encoding utf8
        $checkFailed = $false
        try { & (Join-Path $failureRoot ('scripts\' + $checkScript)) | Out-Null }
        catch { if ($_.Exception.Message -notlike '*Falta el SDK fijado*') { throw }; $checkFailed = $true }
        $failedReport = @(Get-ChildItem -LiteralPath (Join-Path $failureRoot 'artifacts\tests') -Filter validation.json -Recurse)
        if (-not $checkFailed -or $failedReport.Count -ne 1) { throw 'El comprobador no dejó evidencia única de fallo.' }
        $failedChecks = @(Get-Content -LiteralPath $failedReport[0].FullName -Raw | ConvertFrom-Json)
        if (@($failedChecks | Where-Object exitCode -ne 0).Count -eq 0) { throw 'Una validación interrumpida dejó un informe aparentemente correcto.' }
        $auditResults.Add(@{ name="Excepción previa a SDK queda registrada como fallo: $checkScript"; exitCode=0 })
    }
    foreach ($case in @('vulnerability', 'transitive-vulnerability', 'query-error', 'missing-project', 'unknown-format', 'missing-source')) {
        $sample = '{"version":1,"sources":["https://api.nuget.org/v3/index.json"],"projects":[{"path":"synthetic.csproj","frameworks":[]}]}' | ConvertFrom-Json
        if ($case -eq 'vulnerability') { $sample.projects[0].frameworks = @(@{ topLevelPackages=@(@{ id='Synthetic.Package'; vulnerabilities=@(@{ severity='Critical' }) }) }) }
        if ($case -eq 'transitive-vulnerability') { $sample.projects[0].frameworks = @(@{ transitivePackages=@(@{ id='Synthetic.Transitive'; vulnerabilities=@(@{ severity='Low' }) }) }) }
        if ($case -eq 'query-error') { $sample | Add-Member -NotePropertyName problems -NotePropertyValue @('synthetic feed failure') }
        if ($case -eq 'missing-project') { $sample.projects = @() }
        if ($case -eq 'unknown-format') { $sample.version = 999 }
        if ($case -eq 'missing-source') { $sample.sources = @() }
        $rejected = $false
        try { Assert-CleanDependencyAudit -Report $sample -ExpectedProjects 1 } catch { $rejected = $true }
        if (-not $rejected) { throw "La auditoría aceptó el caso inválido $case" }
        $auditResults.Add(@{ name="Auditoría rechaza $case"; exitCode=0 })
    }
    foreach ($target in @(@{ Path='StarvingDisk.slnx'; Count=2; Name='solution' }, @{ Path='tools/StarvingDisk.UiPreview/StarvingDisk.UiPreview.csproj'; Count=1; Name='preview' })) {
        $restoreLog = @(Invoke-ProjectDotnet restore $target.Path --locked-mode --force --nologo)
        $restoreCode = $LASTEXITCODE
        $restoreLog | Set-Content -LiteralPath (Join-Path $auditOutput ($target.Name + '-restore.log')) -Encoding utf8
        if ($restoreCode -ne 0) { $restoreLog | Write-Host; throw 'Falló la restauración bloqueada o su consulta de avisos de seguridad.' }
        $auditResults.Add(@{ name="Restauración bloqueada: $($target.Name)"; exitCode=0 })
        $auditJson = @(Invoke-ProjectDotnet list $target.Path package --vulnerable --include-transitive --format json) -join [Environment]::NewLine
        if ($LASTEXITCODE -ne 0) { throw 'Falló la consulta de vulnerabilidades.' }
        $auditJson | Set-Content -LiteralPath (Join-Path $auditOutput ($target.Name + '-audit.json')) -Encoding utf8
        Assert-CleanDependencyAudit -Report ($auditJson | ConvertFrom-Json) -ExpectedProjects $target.Count
        $auditResults.Add(@{ name="Sin avisos conocidos, directos y transitivos: $($target.Name)"; exitCode=0 })
    }
    Invoke-ProjectDotnet --info | Set-Content -LiteralPath (Join-Path $auditOutput 'dotnet-info.txt') -Encoding utf8
    Write-Host "Auditoría completada: $auditOutput"
}
catch { $auditResults.Add(@{ name='Fallo de auditoría'; exitCode=1; message=$_.Exception.Message }); throw }
finally {
    ConvertTo-Json -InputObject @($auditResults.ToArray()) -Depth 4 | Set-Content -LiteralPath (Join-Path $auditOutput 'validation.json') -Encoding utf8
    Pop-Location
}
