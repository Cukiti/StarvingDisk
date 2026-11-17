. (Join-Path $PSScriptRoot 'dotnet-toolchain.ps1')
Invoke-ProjectDotnet @args
exit $LASTEXITCODE
