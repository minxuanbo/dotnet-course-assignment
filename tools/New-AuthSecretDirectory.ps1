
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
$directory.FullName
