[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName='Plan')]
    [ValidateSet('Graduation_Demo','Graduation_Test')][string] $Plan,
    [Parameter(Mandatory, ParameterSetName='Deploy')][string] $DeploymentSecretPath,
    [Parameter(Mandatory, ParameterSetName='Deploy')][string] $AppSecretPath,
    [Parameter(Mandatory, ParameterSetName='Interactive')][switch] $Interactive,
    [Parameter(ParameterSetName='Deploy')]
    [Parameter(ParameterSetName='Interactive')]
    [switch] $ReadyTestAccounts,
    [Parameter(ParameterSetName='Deploy')]
    [Parameter(ParameterSetName='Interactive')]
    [switch] $UpgradeRules,
    [Parameter(ValueFromPipeline, ParameterSetName='Deploy')][string] $DeploymentInput
)

begin {
    $stdinJson = $null
    function Read-HiddenValue([string] $Prompt) {
        $secure = Read-Host -Prompt $Prompt -AsSecureString
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
        try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) }
        finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer) }
    }
    function New-ProtectedDirectory {
        $identity = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $path = Join-Path ([IO.Path]::GetTempPath()) ('graduation-auth-' + [Guid]::NewGuid().ToString('N'))
        $directory = [IO.Directory]::CreateDirectory($path)
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetOwner($identity)
        $acl.SetAccessRuleProtection($true, $false)
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            $identity, 'FullControl', 'ContainerInherit, ObjectInherit', 'None', 'Allow')
        $acl.AddAccessRule($rule)
        Set-Acl -LiteralPath $directory.FullName -AclObject $acl
        $directory.FullName
    }
}
process {
    if ($DeploymentSecretPath -eq '-') {
        if ($stdinJson -or [string]::IsNullOrWhiteSpace($DeploymentInput)) { throw '请通过管道传入一项部署连接 JSON。' }
        $stdinJson = $DeploymentInput
    }
}
end {
    $ErrorActionPreference = 'Stop'
    $root = $PSScriptRoot
    $database = Join-Path $root 'database'
    $runner = Join-Path $root 'tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll'
    if (-not (Test-Path -LiteralPath $runner)) {
        Write-Host '正在构建项目...'
        dotnet build (Join-Path $root 'Graduation.sln') -c Release
        if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $runner)) { throw '项目构建失败。' }
    }
    if ($Interactive) {
        $secretDir = New-ProtectedDirectory
        $AppSecretPath = Join-Path $secretDir 'app.json'
        $DeploymentSecretPath = Join-Path $secretDir 'deployment.json'
        $deploymentConnection = Read-HiddenValue '部署连接串（输入隐藏）'
        $appConnection = [string] $env:ConnectionStrings__Graduation
        if ([string]::IsNullOrWhiteSpace($appConnection)) {
            $appConnection = Read-HiddenValue '应用连接串（输入隐藏）'
        }
        if ([string]::IsNullOrWhiteSpace($deploymentConnection) -or [string]::IsNullOrWhiteSpace($appConnection)) {
            throw '部署连接串和应用连接串都不能为空。'
        }
        $deployment = [ordered]@{ ConnectionString = $deploymentConnection.Trim() }
        $deployment | ConvertTo-Json | Set-Content -LiteralPath $DeploymentSecretPath -Encoding utf8
        $target = [System.Data.Common.DbConnectionStringBuilder]::new()
        $target.set_ConnectionString($appConnection.Trim())
        $isDemo = $target['Database'] -eq 'Graduation_Demo' -or $target['Initial Catalog'] -eq 'Graduation_Demo'
        $app = [ordered]@{ ConnectionString = $appConnection.Trim(); Passwords = [ordered]@{} }
        if (-not $UpgradeRules) {
            foreach ($login in 'admin','T01','T02','T03','S01','S02','S03','S04','S05') {
                $app.Passwords[$login] = if ($isDemo) { '123456' } elseif ($login -eq 'admin') { 'dotnetadmin' } else { 'dotnetuser' }
            }
        }
        $app | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $AppSecretPath -Encoding utf8
    }
    if ($Plan) {
        dotnet $runner --deployment-plan $database $Plan
    } else {
        $arguments = @('--deploy-auth', $database, $DeploymentSecretPath, $AppSecretPath)
        if ($UpgradeRules -and $ReadyTestAccounts) { throw '升级不能重置测试账号。' }
        if ($ReadyTestAccounts) { $arguments += '--ready-test-accounts' }
        if ($UpgradeRules) { $arguments += '--upgrade-rules' }
        if ($DeploymentSecretPath -eq '-') {
            $stdinJson | dotnet $runner @arguments
        } else {
            dotnet $runner @arguments
        }
    }
    if ($LASTEXITCODE) { throw "数据库部署工具失败（退出码 $LASTEXITCODE）。" }
    if ($Interactive) {
        Write-Host '数据库初始化完成。'
        Write-Host "本机连接配置目录：$secretDir"
        if (-not $UpgradeRules) {
            if ($isDemo) { Write-Host '仅限本机演示：9 个种子账号初始密码均为 123456，首次登录必须改密。' }
            else { Write-Host '测试库默认账号：admin / dotnetadmin，其他测试账号 / dotnetuser' }
        }
    }
}
