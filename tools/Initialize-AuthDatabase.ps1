
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $DeploymentSecretPath,
    [Parameter(Mandatory)][string] $AppSecretPath,
    [switch] $ReadyTestAccounts,
    [Parameter(ValueFromPipeline)][string] $DeploymentInput
)

begin { $stdinJson = $null }

process {
    if ($DeploymentSecretPath -eq '-') {
        if ($stdinJson -or [string]::IsNullOrWhiteSpace($DeploymentInput)) {
            throw '请通过管道传入一项部署连接 JSON。'
        }
        $stdinJson = $DeploymentInput
    }
}

end {
    $ErrorActionPreference = 'Stop'
    $repository = Split-Path -Parent $PSScriptRoot
    $project = Join-Path $repository 'tests/Graduation.Tests'
    $database = Join-Path $repository 'database'
    $arguments = @(
        'run', '--project', $project, '-c', 'Release', '--no-build', '--',
        '--deploy-auth', $database, $DeploymentSecretPath, $AppSecretPath
    )
    if ($ReadyTestAccounts) { $arguments += '--ready-test-accounts' }
    if ($DeploymentSecretPath -eq '-') {
        $stdinJson | & dotnet @arguments
    } else {
        & dotnet @arguments
    }
    if ($LASTEXITCODE -ne 0) { throw "认证部署失败（退出码 $LASTEXITCODE）。" }
}
