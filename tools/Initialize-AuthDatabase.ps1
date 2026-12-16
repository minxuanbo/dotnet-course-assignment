[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Plan')]
    [ValidateSet('Graduation_Demo','Graduation_Test')][string] $Plan,
    [Parameter(Mandatory, ParameterSetName='Deploy')][string] $DeploymentSecretPath,
    [Parameter(Mandatory, ParameterSetName='Deploy')][string] $AppSecretPath,
    [Parameter(ParameterSetName='Deploy')][switch] $ReadyTestAccounts,
    [Parameter(ValueFromPipeline, ParameterSetName='Deploy')][string] $DeploymentInput
)

begin { $stdinJson = $null }
process {
    if ($DeploymentSecretPath -eq '-') {
        if ($stdinJson -or [string]::IsNullOrWhiteSpace($DeploymentInput)) { throw '请通过管道传入一项部署连接 JSON。' }
        $stdinJson = $DeploymentInput
    }
}
end {
    $ErrorActionPreference = 'Stop'
    $root = Split-Path -Parent $PSScriptRoot
    $database = Join-Path $root 'database'
    $runner = Join-Path $root 'tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll'
    if ($Plan) {
        dotnet $runner --deployment-plan $database $Plan
    } else {
        $arguments = @('--deploy-auth', $database, $DeploymentSecretPath, $AppSecretPath)
        if ($ReadyTestAccounts) { $arguments += '--ready-test-accounts' }
        if ($DeploymentSecretPath -eq '-') {
            $stdinJson | dotnet $runner @arguments
        } else {
            dotnet $runner @arguments
        }
    }
    if ($LASTEXITCODE) { throw "数据库部署工具失败（退出码 $LASTEXITCODE）。" }
}
