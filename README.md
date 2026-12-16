# 毕设报名管理系统

## 从提交生成运行包

在 Windows 上使用 PowerShell 7.4+、.NET 10 SDK 和 Git。在 Git 工作树执行 `./tools/New-Delivery.ps1`。打包器从 HEAD 导出洁净源码，在独立目录锁定还原、构建、无库测试和发布，最后输出 `TestResults/delivery-*/Graduation-*.zip` 与 SHA-256。只分发该 ZIP。包根的 `COMMIT.txt` 记录源提交，`web/` 是依赖 ASP.NET Core 10 共享运行时的 Release 站点。未提交改动、本机配置和构建缓存不随包分发。

解压后在包根或源码根执行下列命令。若证书未受信任，执行 `dotnet dev-certs https --trust` 并确认系统提示。部署前应将 .NET 10 共享运行时更新至 10.0.16 或更新的受支持补丁。 [Microsoft 安全公告](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)

```powershell
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore
dotnet run --project tests/Graduation.Tests -c Release --no-build
./tests/Test-DeploymentPlan.ps1
./tools/Initialize-AuthDatabase.ps1 -Plan Graduation_Demo
dotnet dev-certs https --check --trust
```

无参数测试在随机端口检查登录、无库 503、匿名请求、模板与测试路由。预览仅显示执行顺序和需要绑定 `@AppLogin` 的批号，不读取凭据、不连接数据库。更新依赖时用 `dotnet restore Graduation.sln --force-evaluate`，审查各项目的 `packages.lock.json` 后一并提交。

## 初始化已有空库

仅由数据库负责人部署。准备 SQL Server 2022、独立的 `Graduation_Demo` 或 `Graduation_Test`，开启 `ALLOW_SNAPSHOT_ISOLATION`，为每个库建立默认库指向该库的独立 SQL 应用登录。部署身份须能核对登录、创建对象和数据库用户并授予过程执行权。Web 仅使用应用登录。远端证书和权限边界见 [#02](.scratch/graduation/issues/02-db-access.md) 与 [#04](.scratch/graduation/issues/04-remote-smoke.md)，#04 的只读冒烟只验证过 TEST。

```powershell
$dir = ./tools/New-AuthSecretDirectory.ps1 -PrepareDeployment
$appSecretPath = Join-Path $dir 'app.json'
$deploymentSecretPath = Join-Path $dir 'deployment.json'
```

新目录只授权当前 Windows 用户，包含 [应用配置](tools/app.example.json) 和 [部署配置](tools/deployment.example.json) 两种结构。首次使用生成 9 个独立随机初始密码。使用已有配置时直接指定原受限路径。分别在本地填入两个 `ConnectionString`，同一服务器、同一目标库、不同身份。连接格式如下。自签环境必须通过可信渠道核对公开叶证书，填写其绝对路径并按 JSON 规则转义反斜线。名称匹配且系统已信任的证书链可省略 `ServerCertificate`。

```text
Server=tcp:<host>,<port>;Database=Graduation_Demo;User ID=<login>;Password=<password>;Encrypt=Mandatory;TrustServerCertificate=False;ServerCertificate=<verified-leaf-path>
```

```powershell
./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath $deploymentSecretPath -AppSecretPath $appSecretPath
```

若部署身份只允许进程内使用，由负责人将内存中单条 JSON 通过 `$deploymentJson | ./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath '-' -AppSecretPath $appSecretPath` 传入。管理口令不落盘、不写命令文本或日志。仅 TEST 首次部署可加 `-ReadyTestAccounts`，S05 仍须改密。

部署器在同一事务内取得写锁，执行 001–003、Grant-AppPermissions、010、Grant-RolePermissions、015–085。随后按文件名顺序执行 `database/090-*.sql` 起的数字前缀扩展，按独行 GO 分批，对使用 `@AppLogin` 的批次绑定应用登录。新扩展须可重跑。保留 `900-demo-seed.sql` 给 Demo 最后执行。额外的 Grant 文件、非数字脚本和 `tests/` 夹具不参与。SQL 错误会回滚，按脚本名、错误号和行号排查，52904 表示需核对快照隔离。

## 演示与恢复

- 实际登录名沿用 003 种子。管理员 `admin`，教师 `T01`–`T03`，学生 `S01`–`S05`。由负责人在受限目录取初始密码，首次登录进入 `/account/password`。彩排前完成改密，忘记密码由管理员在用户管理重置。重跑部署保留既有密码和角色分配。
- 由负责人在 Demo 执行只读 [Verify-Demo.sql](tools/Verify-Demo.sql)。预期快照隔离 ON，3 个内置角色、26 个基线权限点（扩展可增加权限）、1/3/5 人、两个有效唯一筛选索引。2026 学年 L=3，报名开启，初装前后各一天可报，随后两天审核。乙“实验室预约数据分析”由 T03 指导，名额 2。丙“图书借阅趋势分析”由 T02 指导，名额 1。两题面向软件工程与计算机科学与技术。报名和邀请均为零，甲“校园能耗可视化”留给 T01 现场发布。
- **保存和恢复初态。** 首登改密并核对上述结果后，由数据库负责人按授权在演示前保存独立 Demo 备份，记录时间和包的 COMMIT。彩排后停站、关闭连接，由负责人核对库名、独占权和备份版本，在获准的隔离演示环境还原该备份，复核应用登录映射、快照隔离与只读结果。重新启动并用新浏览器会话登录，管理员按当天时间调整报名与审核窗口。未获准还原时保留现库，使用另行准备的独立空 Demo。重跑种子不会清除现场记录。测试报名、并发与负载数据仅进入 TEST。

## HTTPS 启动

```powershell
$appConfig = Get-Content -LiteralPath $appSecretPath -Raw | ConvertFrom-Json
$previous = $env:ConnectionStrings__Graduation
try {
    $env:ConnectionStrings__Graduation = $appConfig.ConnectionString
    if (Test-Path ./web/Graduation.Web.dll) {
        Push-Location web
        try { dotnet Graduation.Web.dll --urls https://localhost:7141 } finally { Pop-Location }
    } else {
        dotnet run --project src/Graduation.Web -c Release --no-build --urls https://localhost:7141
    }
} finally {
    $env:ConnectionStrings__Graduation = $previous
    Remove-Variable appConfig
}
```

打开 <https://localhost:7141/login>。在 TEST 使用独立演练批次，由管理员开启报名，教师发布一题，学生登录后在目录打开详情、填写个人陈述并提交，到“我的报名”确认待审核。账号及客户端 IP 每五分钟分别最多尝试 5 次和 30 次。

## AI 与依赖

Codex 参与了 #29 的部署器、Demo 种子、锁文件与打包流程。用上述无库命令检查脚本计划和构建，真实库验证结果见 [#29](.scratch/graduation/issues/29-delivery-build.md)。

Codex 参与了 #12 的学生报名表单、我的报名、050 数据库过程和回归测试。部署顺序、独立测试数据和受限验收命令见 [#12 工单](.scratch/graduation/issues/12-apply.md)。

Codex 参与了 #01 的解决方案骨架和 MVC 登录页，以及 #03 的认证服务、权限、会话、数据库迁移和验收代码。可用无参数 HTTP 套件和独立 SQL Server 套件核查相应行为。

|组件|实际版本|来源与原始许可|
|---|---|---|
|ASP.NET Core 与 .NET 共享框架|10.0|[ASP.NET Core 源码及许可](https://github.com/dotnet/aspnetcore) · [.NET Runtime 源码及许可](https://github.com/dotnet/runtime)|
|Microsoft.Data.SqlClient|8.0.0|[官方 NuGet 包](https://www.nuget.org/packages/Microsoft.Data.SqlClient/8.0.0) · [版本源码](https://github.com/dotnet/SqlClient/tree/v8.0.0) · [MIT 许可和随附声明](third_party/Microsoft.Data.SqlClient/8.0.0/)|
|Microsoft.Bcl.Cryptography|10.0.16|[官方 NuGet 包](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) · [MIT 许可和随附声明](third_party/Microsoft.Bcl.Cryptography/10.0.16/)|
