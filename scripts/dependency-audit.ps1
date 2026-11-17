function Assert-CleanDependencyAudit {
    param($Report, [int]$ExpectedProjects)
    if ($Report.version -ne 1 -or @($Report.projects).Count -ne $ExpectedProjects -or
        @($Report.problems).Where({ $null -ne $_ }).Count -gt 0 -or
        -not (@($Report.sources) -contains 'https://api.nuget.org/v3/index.json')) {
        throw 'Auditoría incompleta o fuente de avisos no verificada; no se considera limpia.'
    }
    foreach ($project in $Report.projects) {
        if (-not $project.path -or @($project.problems).Where({ $null -ne $_ }).Count -gt 0) { throw 'Auditoría de proyecto incompleta.' }
        foreach ($framework in $project.frameworks) {
            foreach ($package in @($framework.topLevelPackages) + @($framework.transitivePackages)) {
                if (@($package.vulnerabilities).Where({ $null -ne $_ }).Count -gt 0) { throw "Dependencia con vulnerabilidades conocidas: $($package.id)" }
            }
        }
    }
}
