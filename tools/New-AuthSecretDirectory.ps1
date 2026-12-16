param([switch] $PrepareDeployment)

$ErrorActionPreference = 'Stop'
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
if ($PrepareDeployment) {
    Copy-Item "$PSScriptRoot/deployment.example.json" (Join-Path $path 'deployment.json')
    $app = Get-Content "$PSScriptRoot/app.example.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($login in @($app.Passwords.Keys)) {
        $app.Passwords[$login] = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    }
    $app | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $path 'app.json') -Encoding utf8
}
$directory.FullName
