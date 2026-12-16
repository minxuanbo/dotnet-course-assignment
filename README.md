
# 毕设报名管理系统

## 构建和本地检查

使用 .NET 10 SDK。仅在本机 HTTPS 开发证书尚未受信任时，执行 `dotnet dev-certs https --trust` 并确认系统提示。

```powershell
dotnet restore Graduation.sln
dotnet build Graduation.sln -c Release --no-restore
dotnet run --project tests/Graduation.Tests -c Release --no-build
dotnet dev-certs https --check --trust
```

无参数验收入口用本机 Kestrel 随机端口检查匿名请求、中文表单、防伪和无数据库时的 503。部署前应将 .NET 10 共享运行时更新至 10.0.16 或更新的受支持补丁。 [Microsoft 安全公告](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)

## 初始化认证数据库

作业库为 `Graduation_Dev`、`Graduation_Demo` 和 `Graduation_Test`。数据库负责人先为目标库创建独立 SQL 登录，设置默认库为目标库。部署身份在目标库执行建表、部署过程、种子写入和授权。Web 登录只需得到指定过程的 `EXECUTE`。数据库边界和远端证书证据见 [#02](.scratch/graduation/issues/02-db-access.md)。

1. 用 `tools/New-AuthSecretDirectory.ps1` 创建当前 Windows 用户专用的临时目录，或使用同等保护的仓库外目录。应用 JSON 包含 `ConnectionString` 和 `Passwords`。`Passwords` 以 `admin`、`T01`–`T03`、`S01`–`S05` 为键，每个值是本地交付的 10–128 字符口令。表、过程和种子脚本在 `database/`。
2. 由数据库负责人提供部署连接。专用部署身份可使用仓库外的受保护 JSON，只需 `ConnectionString`。若负责人使用仅限进程内的已授权凭据，将内存中的部署 JSON 通过 PowerShell 管道交给脚本。应用进程始终使用应用专用账号。

```powershell
$deploymentJson | .\tools\Initialize-AuthDatabase.ps1 -DeploymentSecretPath '-' -AppSecretPath $appSecretPath
```

迁移在目标库内以一个事务应用。首次建入角色、权限、测试人名与专业资料。重跑更新认证过程和授权并保留现有种子、密码及角色分配。添加 `-ReadyTestAccounts` 可在**首次部署 Graduation_Test** 时预置八个已满足首次改密条件的账号，S05 保留临时密码状态。开发与演示的初始账号均需首次改密。

连接字符串可按以下格式填写。证书路径指向可信渠道确认的 SQL 对端公开叶证书。使用系统已信任且名称匹配的证书链时，可以省略 `ServerCertificate`。

```text
Server=tcp:<host>,<port>;Database=Graduation_Test;User ID=<app-login>;Password=<password>;Encrypt=Mandatory;TrustServerCertificate=False;ServerCertificate=<verified-leaf-path>
```

## HTTPS 登录和真实 SQL 验收

```powershell
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --sql $appSecretPath

$appConfig = Get-Content -LiteralPath $appSecretPath -Raw | ConvertFrom-Json
try {
    $env:ConnectionStrings__Graduation = $appConfig.ConnectionString
    dotnet run --project src/Graduation.Web -c Release --no-build --urls https://localhost:7141
} finally {
    Remove-Item Env:ConnectionStrings__Graduation -ErrorAction SilentlyContinue
    Remove-Variable appConfig
}
```

打开 <https://localhost:7141/login>。在 Graduation_Test 中用已预置的 `admin`、`T01`、`S01` 分别验证三类身份。连续尝试受账号及客户端 IP 两个窗口限制，每五分钟最多分别尝试 5 次和 30 次。工作区显示本人姓名，登出清除 Cookie 并结束同一账号的旧会话。

[首次改密和本人改密](.scratch/graduation/issues/05-change-password.md)接续 `/account/password`。登入临时账号后，服务端只允许进入此页或登出，实际改密表单由 #05 交付。该票复用 `CookieSessionEvents.ReadKey`、`AccountPasswords` 和 `IAccountAuthStore` 的本人读密文及条件改密方法。后续受保护动作通过 `[RequiresPermission("权限码")]` 使用每次请求重新查询的权限。

## AI 与依赖

Codex 参与了 #12 的学生报名表单、我的报名、050 数据库过程和回归测试。部署顺序、独立测试数据和受限验收命令见 [#12 工单](.scratch/graduation/issues/12-apply.md)。

Codex 参与了 #01 的解决方案骨架和 MVC 登录页，以及 #03 的认证服务、权限、会话、数据库迁移和验收代码。可用无参数 HTTP 套件和独立 SQL Server 套件核查相应行为。

|组件|实际版本|来源与原始许可|
|---|---|---|
|ASP.NET Core 与 .NET 共享框架|10.0|[ASP.NET Core 源码及许可](https://github.com/dotnet/aspnetcore) · [.NET Runtime 源码及许可](https://github.com/dotnet/runtime)|
|Microsoft.Data.SqlClient|8.0.0|[官方 NuGet 包](https://www.nuget.org/packages/Microsoft.Data.SqlClient/8.0.0) · [版本源码](https://github.com/dotnet/SqlClient/tree/v8.0.0) · [MIT 许可和随附声明](third_party/Microsoft.Data.SqlClient/8.0.0/)|
|Microsoft.Bcl.Cryptography|10.0.16|[官方 NuGet 包](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) · [MIT 许可和随附声明](third_party/Microsoft.Bcl.Cryptography/10.0.16/)|
