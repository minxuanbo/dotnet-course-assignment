# 毕设报名管理系统

基于 .NET 10、ASP.NET Core MVC、Razor、Cookie 会话和 SQL Server 的毕设双选报名系统。学生提交志愿，教师与已接受邀请的联合指导教师共用同一份报名名单完成审核和退出，数据库事务保证唯一录取、名额上限、联动失效与回滚。

## 当前交付状态

- 本地工单共 50 张。工单 #30 完成后，47 张为 `done`；[#27 五名新用户试用](.scratch/graduation/issues/27-usability-session.md)、[#31 第二台电脑复现](.scratch/graduation/issues/31-clean-machine.md) 和 [#32 现场演示与答辩](.scratch/graduation/issues/32-live-demo.md) 保持 `ready-for-human`，验收项未勾选。
- 官方必做 22 项功能、V01–V22 和 X01–X11 已按 [#28 基线验收](.scratch/graduation/issues/28-baseline-acceptance.md) 记录通过。N05 真人易用性仍由 #27 跟踪；N08 换机复现由 #31 跟踪；现场 8 分钟演示由 #32 跟踪。
- 录音补充 #33–#39 与官方选做 #40–#50 均已实现并单独验收，范围与边界见[完整设计方案](毕设报名管理系统_完整设计方案.md) §12 和[工单总览](工单总览.md)。
- #25 已按用户授权调整为“本机 Release Web 连接远端 `Graduation_Test`”，不再要求 Web 与 SQL Server 同机。最终 2540 复测：目录 200 次 P95 为 311.2101 ms、全部 200；报名 200 次 P95 为 2531.1643 ms、全部 303、0 次 503。
- 当前实现默认强制“先报名后审核”（`ReviewStart >= RegEnd`，无配置开关）。结果公布列表和统计未匹配名单均支持筛选、总数、每页 10/20/50 条及前后页；统计导出按当前学年和搜索词重新读取完整匹配集。所有 HTTP 响应设置 `Cache-Control: no-store`；界面时间统一按北京时间 `yyyy-MM-dd HH:mm` 显示并标明“北京时间”，表单使用显式标签关联，日志与退出记录提供 `role="status"` 加载提示。
- `Graduation-21c376350ef5.zip` 是 #29 的历史交付包，不包含后续代码审查修复。最终交付包与 SHA-256 须由主会话在最终冻结提交后重新运行 `./tools/New-Delivery.ps1` 生成并补记。

## 前置环境

实测交付环境为 Windows 10.0.26300、PowerShell 7.7.0、.NET SDK 10.0.401、ASP.NET Core 10.0.12、远端 SQL Server 2022 Developer Linux 16.0.4335.5。新机器至少需要：

|组件|要求|说明|
|---|---|---|
|操作系统与 PowerShell|Windows 10/11，PowerShell 7.4 或更新版本|仓库脚本要求 PowerShell 7.4+，实测 7.7.0|
|.NET SDK|.NET 10 SDK，实测 10.0.401|运行 `dotnet --list-sdks` 核对|
|ASP.NET Core 运行时|10.0 共享运行时，实测 10.0.12|部署建议升级到 10.0.16 或更新的受支持补丁，见 [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)|
|数据库|SQL Server 2022，已开启 `ALLOW_SNAPSHOT_ISOLATION`|当前远端为 `tcp:l.kpoier.com,1344`；本机无需另装 SQL Server|
|数据库范围|获准的 `Graduation_Dev`、`Graduation_Demo`、`Graduation_Test`|部署器只允许初始化 Demo 或 Test；写测试只允许 Test|
|HTTPS|受本机信任的开发证书或等效证书|配置数据库连接后，应用拒绝非 HTTPS 请求|
|浏览器（仅界面验收）|Chrome for Testing 159.0.8154.107、Edge 159.0.4402.55|#26 实测 1366×768、1920×1080 和 390×844 窄屏|
|Python 与 Playwright（仅浏览器脚本）|Python 3.12.10、Playwright 1.66.0|不是应用运行依赖|

## 工程结构

|路径|职责|
|---|---|
|`Graduation.sln`|五个项目的解决方案入口|
|`src/Graduation.Domain`|账号、状态与业务规则枚举，无 HTTP 和 SQL 依赖|
|`src/Graduation.Application`|用例接口、输入输出和会话契约|
|`src/Graduation.Infrastructure`|`Microsoft.Data.SqlClient` 实现、连接门禁、参数化存储过程调用|
|`src/Graduation.Web`|MVC 控制器、Razor 视图、Cookie 认证、权限、防伪、PDF 与 XLSX 输出|
|`tests/Graduation.Tests`|默认无库 HTTP 套件、部署计划检查和按显式参数运行的 SQL 验收入口|
|`database/`|按编号执行的建表、过程、权限和种子脚本|
|`tools/`|秘密目录、部署器、交付打包器、只读 Demo 核对 SQL 和无密示例配置|
|`third_party/`|17 个 NuGet 包的原始许可证、第三方声明与审计表|
|`.scratch/graduation/`|规格、工单、验收记录和已提交证据|

## 从源码构建与离线测试

在仓库根目录执行：

```powershell
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore
dotnet run --project tests/Graduation.Tests -c Release --no-build
./tests/Test-DeploymentPlan.ps1
```

离线测试前应清除进程级 `ConnectionStrings__Graduation`。默认无参数测试不读取数据库配置、不连接数据库，使用测试宿主和合成夹具检查认证、HTTP 状态、视图、权限、防伪和主要业务契约。需要检查额外无库入口时可运行：

```powershell
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --roles-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --menu-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --favorites-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --catalog-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --correction-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --exit-history-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --audit-log-http
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --remove-joint-check
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --transfer-lead-offline database/107-transfer-lead.sql
```

`./tests/Test-DeploymentPlan.ps1` 只用临时脚本检查部署顺序、数字扩展自动发现、`GO` 分批与 `@AppLogin` 绑定，不连接数据库。更新依赖时应先运行 `dotnet restore Graduation.sln --force-evaluate`，审查五个 `packages.lock.json` 与 `third_party/` 后一并提交。

生成洁净交付包：

```powershell
./tools/New-Delivery.ps1
```

脚本从 `git archive HEAD` 导出已提交源码，在独立目录锁定还原、Release 构建、运行无库测试和部署计划检查，输出 `TestResults/delivery-*/Graduation-*.zip` 与 SHA-256。交付包包含 `COMMIT.txt`、源码、数据库脚本、测试、`third_party/` 和发布站点 `web/`，不包含未提交改动、本机秘密配置、PDB/PFX 或测试宿主。仓库中已有的 `Graduation-21c376350ef5.zip` 仅为 #29 历史包；主会话须在最终冻结提交后重新运行脚本并补记真实最终包路径与 SHA-256。

## 连接配置、秘密与 TLS

仓库只提交无密结构示例：[tools/app.example.json](tools/app.example.json) 和 [tools/deployment.example.json](tools/deployment.example.json)。`tcp:l.kpoier.com,1344` 是老师/负责人授权且非秘密的测试实例地址；禁止入库的是真实登录凭据、密码、证书/私钥或生产秘密，以及包含这些内容的连接串和日志。

### 生成受限秘密目录

```powershell
$secretDir = ./tools/New-AuthSecretDirectory.ps1 -PrepareDeployment
$appSecretPath = Join-Path $secretDir 'app.json'
$deploymentSecretPath = Join-Path $secretDir 'deployment.json'
```

脚本在系统临时目录创建仅当前 Windows 用户可访问的新目录，生成：

- `app.json`：空的 `ConnectionString`，以及 `admin`、`T01`–`T03`、`S01`–`S05` 九个独立随机初始密码；
- `deployment.json`：空的部署身份 `ConnectionString`。

由数据库负责人在本机受限目录中填入两个连接串。应用身份与部署身份必须使用同一服务器、同一目标库和不同登录；应用登录只拥有指定过程的 `EXECUTE`，不得拥有基表读写或建表权。

连接串格式如下，尖括号内容均为占位符：

```text
Server=tcp:l.kpoier.com,1344;Database=Graduation_Demo;User ID=<login>;Password=<password>;Encrypt=Mandatory;TrustServerCertificate=False;ServerCertificate=<verified-leaf-absolute-path>
```

- `Server` 为远端地址时使用获授权的 `tcp:l.kpoier.com,1344`；本机实例可改为本机地址。该测试实例地址不是秘密，但真实登录、密码、证书/私钥与生产秘密不得写入仓库。[tools/Test-RemoteSql.cs](tools/Test-RemoteSql.cs) 的只读检查固定目标为 `tcp:l.kpoier.com,1344` 与 `Graduation_Test`，不得放宽该目标约束。
- 自签或私有 CA 环境须通过可信渠道核对服务器公开叶证书，把其绝对路径填入 `ServerCertificate`；JSON 中反斜线需转义。
- 系统已信任且名称匹配的证书链可省略 `ServerCertificate`，但仍保持 `Encrypt=Mandatory;TrustServerCertificate=False`。
- `GraduationSqlConnection` 只接受 `Graduation_Dev`、`Graduation_Demo`、`Graduation_Test`，并拒绝 `TrustServerCertificate=True` 与 `Encrypt=Optional`。当前实现不支持明文数据库连接，也不能通过“关闭证书校验”接入。
- 配置数据库连接后应用强制 HTTPS；非 HTTPS 请求返回 400。本地启动前可执行 `dotnet dev-certs https --check --trust`。

若部署身份只允许在进程内使用，可由负责人把内存中的单条 JSON 通过标准输入传入，不落盘、不出现在命令行：

```powershell
$deploymentJson | ./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath '-' -AppSecretPath $appSecretPath
```

## 空库准备与完整部署顺序

仅由数据库负责人操作已授权的隔离库。目标库须为 SQL Server 2022、兼容级别 130 以上并开启 `ALLOW_SNAPSHOT_ISOLATION`。部署身份须能核对登录与数据库用户、创建对象并授予过程执行权；Web 只使用受限应用登录。

先查看部署计划，再执行真实部署：

```powershell
./tools/Initialize-AuthDatabase.ps1 -Plan Graduation_Demo
./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath $deploymentSecretPath -AppSecretPath $appSecretPath
```

部署器 [AuthDatabaseDeployment.cs](tests/Graduation.Tests/AuthDatabaseDeployment.cs) 在单事务中先检查快照隔离，再取得 `Graduation.Write.v1` 排他锁，按下列顺序执行：

1. 基线：`001-auth-schema.sql`、`002-auth-procedures.sql`、`003-auth-seed.sql`、`Grant-AppPermissions.sql`、`010-role-permissions.sql`、`Grant-RolePermissions.sql`、`015-user-management.sql`、`020-batch-windows.sql`、`025-user-roles.sql`、`030-topics.sql`、`035-invitations.sql`、`040-topic-discovery.sql`、`045-reply-invite.sql`、`050-applications.sql`、`055-withdraw-application.sql`、`060-roster-reject.sql`、`065-review-approve.sql`、`070-record-exit.sql`、`075-topic-change.sql`、`080-my-result.sql`、`085-advisees.sql`。
2. 扩展：自动发现并排序所有 `>=090` 的数字前缀脚本，当前依次为 `090-t35-edit-statement.sql`、`091-t37-review-order.sql`、`092-t40-permission-catalog.sql`、`093-t38-favorites.sql`、`096-t36-application-pdf.sql`、`097-t39-manage-core-records.sql`、`098-t42-close-topic.sql`、`099-admission-correction.sql`、`101-audit-log.sql`、`102-exit-history.sql`、`103-leave-joint.sql`、`104-result-release.sql`、`105-remove-joint.sql`、`106-global-statistics.sql`、`107-transfer-lead.sql`。
3. Demo 收尾：仅 `Graduation_Demo` 最后执行 `900-demo-seed.sql`；`Graduation_Test` 不加载该文件。

部署器按独立行 `GO` 分批，只对含有效 `@AppLogin` 的批次绑定应用登录，排除 `Grant-*.sql`、非数字脚本与测试夹具。`003-auth-seed.sql` 在已有账号时直接返回，不覆盖改后密码；`900-demo-seed.sql` 仅在空 Demo 首次建立演示批次。SQL 错误会整体回滚，错误 52904 表示快照隔离未开启；其他错误按脚本名、错误号和行号排查。

仅 `Graduation_Test` 首次初始化可使用 `-ReadyTestAccounts`。该开关把除 `S05` 外的种子账号设为无需首次改密，`S05` 仍需改密；Demo 不应使用该开关。

## 账号、首登与演示恢复

### 种子账号

|登录名|显示名|角色|资料|
|---|---|---|---|
|`admin`|系统管理员|管理员|无教师或学生资料|
|`T01`|陈岚|教师|工号 `T01`|
|`T02`|黄明|教师|工号 `T02`|
|`T03`|许航|教师|工号 `T03`|
|`S01`|林晓|学生|软件工程|
|`S02`|周宁|学生|软件工程|
|`S03`|郑悦|学生|软件工程|
|`S04`|彭然|学生|计算机科学与技术|
|`S05`|吴晴|学生|计算机科学与技术|

### 取密、首登与重置

- 初始密码只存在负责人本机受限目录的 `app.json` `Passwords` 对象中，不写入仓库、命令历史、日志或聊天。由负责人在本机读取并通过安全渠道交给使用者。
- 首次登录后系统只允许进入 `/account/password` 改密或登出；改密后旧密码和旧会话失效。
- 忘记密码时由管理员在 `/users` 执行重置；临时密码仍要求首次改密。`admin` 同时是权限维护入口，重置或停用前须确认仍有其他可维护授权的启用账号。
- 登录限流只统计失败，不消耗成功登录额度。账号连续失败达到 5 次或同一规范化来源地址失败达到 30 次后，在五分钟窗口内阻断；成功登录清除该账号的连续失败计数。

### Demo 初始状态

- 2026 学年批次，`WishLimit = 3`，报名开启；初装时刻为 t 时，报名窗为 `t-1d` 至 `t+1d`，审核窗为 `t+1d` 至 `t+3d`。
- 乙“实验室预约数据分析”：T03 主指导，名额 2，面向软件工程与计算机科学与技术。
- 丙“图书借阅趋势分析”：T02 主指导，名额 1，面向软件工程与计算机科学与技术。
- 甲“校园能耗可视化”不预置，留给 T01 现场发布。
- 初始 0 报名、0 邀请；3 个内置角色、26 个基线权限点，加上首次引导的 7 个扩展权限点后总计 33 个权限点。

### 只读核对 Demo

由数据库负责人对 `Graduation_Demo` 执行 [tools/Verify-Demo.sql](tools/Verify-Demo.sql)。核对项包括：数据库名、快照隔离 ON、3 个内置角色、33 个权限点、9 个账号、3 名教师、5 名学生、2026 学年批次及窗口、乙和丙及专业关联、0 报名、0 邀请，以及 `UX_Application_EverApproved`、`UX_Invitation_Live` 两项唯一筛选索引。

### 保存与恢复

1. 首登改密并核对 Demo 初态后，由数据库负责人按授权在彩排前保存独立 Demo 备份，记录时间、源提交和备份标识。
2. 彩排或测试后停站并关闭数据库连接，由负责人核对目标库名、独占权和备份版本，在获准的隔离演示环境还原该备份，复核应用登录映射、快照隔离与 `Verify-Demo.sql` 结果。
3. 重新启动站点，用新浏览器会话登录；管理员按当天时间调整报名与审核窗口。
4. 未获准还原时保留现库，使用另行准备的独立空 Demo；重跑 `900-demo-seed.sql` 不会清除或重置已有现场数据。

实际备份文件生成、还原演练和现场首登改密尚未在本仓库自动化中执行，交数据库负责人、#31 和 #32 完成并留证。测试报名、并发和负载数据只写入 `Graduation_Test`。

## 启动与演示流程

设置进程级连接环境变量后以 HTTPS 启动。下面脚本不打印连接串或密码：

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

打开 <https://localhost:7141/login>。推荐演示顺序：管理员核对批次与权限；T01 发布甲并邀请 T02；T02 在收件箱接受；S01 报甲和乙，S02 报甲；T02 通过 S01 并观察乙失效；T02 二次确认办理退出；T01 补录 S02；双方核对“我的毕设”和“我指导的学生”。完整 8 分钟脚本见设计方案 §15，#32 尚未现场执行。

## 验证记录与证据索引

|验证项|环境与命令|结果与证据|
|---|---|---|
|Release 构建|Windows，SDK 10.0.401；`dotnet build Graduation.sln -c Release --no-restore`|5 个项目全部成功，0 错误、0 警告；#30 最终离线验证记录见 [#30](.scratch/graduation/issues/30-delivery-docs.md)|
|默认离线测试|`dotnet run --project tests/Graduation.Tests -c Release --no-build`|不连接数据库；当前代码审查修复的默认套件与专项入口全部 PASS，历史 #30 输出见对应工单|
|部署计划|`./tests/Test-DeploymentPlan.ps1`|基线、授权、扩展排序、`GO` 分批、`@AppLogin` 与 Demo/TEST 差异全部通过|
|代码审查修复离线回归|清除 `ConnectionStrings__Graduation` 后运行 Release 构建、默认套件、全部无库专项入口与部署计划检查|全部通过，不连接数据库；覆盖默认强制顺序窗口、撤回题 Leave/Remove 契约、登录失败限流、全局 no-store、303 筛选回写、结果/统计分页与导出、共享 RowVersion、显式标签/北京时间/加载节点。真实 TEST 复测待主会话执行|
|历史洁净交付包（#29）|`./tools/New-Delivery.ps1`|历史包 `Graduation-21c376350ef5.zip` SHA-256 `15DC547482D66B0C470B0B061716B4E88A4E5791739D572296D4E3FE915DE89B`，仅对应 #29 冻结提交，不作为当前最终包；[构建日志](.scratch/graduation/evidence/29/build-release.txt) · [交付记录](.scratch/graduation/evidence/29/delivery.md)|
|最终交付包（待生成）|最终冻结提交后运行 `./tools/New-Delivery.ps1`|尚未生成；主会话须重新运行并补记实际包路径与 SHA-256|
|官方必做验收|#28 两阶段 TEST 实测|V01–V22、X01–X11 通过；[基线验收记录](.scratch/graduation/issues/28-baseline-acceptance.md) · [100 轮并发](.scratch/graduation/evidence/28/race8533/rounds.jsonl) · [边界与回滚](.scratch/graduation/evidence/28/race8533/edges.jsonl)|
|并发与故障注入|#23 独立 SQL 会话 100 轮 + 故障注入|双审、抢位、重复报名、越志愿均零违规；[并发记录](.scratch/graduation/evidence/23/n02.jsonl) · [边界记录](.scratch/graduation/evidence/23/edges.jsonl)|
|权限与会话|#24、#28 X09/X10|跨题、伪造路径、撤权、旧票据全部拒绝，无目标数据泄露；[#24](.scratch/graduation/issues/24-access-checks.md) · [8532 快照](.scratch/graduation/evidence/28/access8532.db.json)|
|性能|#25 2540 远端 TEST，1,000 题、10,000 报名|目录 P95 311.2101 ms、全 200；报名 P95 2531.1643 ms、全 303、0 次 503；[HTTP 原始数据](.scratch/graduation/evidence/N01-2540-20261216-044433.csv) · [SqlClient 事件](.scratch/graduation/evidence/N01-2540-20261216-044433.sql.csv) · [落库核对](.scratch/graduation/evidence/N01-2540-20261216-044433.results.csv)|
|双浏览器|#26 Chrome/Edge × 1366/1920，另补 8430|5 次真实流程、140 个测点横向溢出均为 0；[Chrome1366](.scratch/graduation/evidence/26/Chrome1366/result.json) · [Chrome1920](.scratch/graduation/evidence/26/Chrome1920/result.json) · [Edge1366](.scratch/graduation/evidence/26/Edge1366/result.json) · [Edge1920](.scratch/graduation/evidence/26/Edge1920/result.json) · [8430 补测](.scratch/graduation/evidence/26/Chrome1366-8430/result.json)|
|扩展真实库验收|#43、#48、#50 各自在 TEST 执行|#43 `--correction-sql` 退出码 0、清理后恢复基线；#48 `--transfer-lead-sql` 通过且无残留；#50 只读导出与数据库逐行一致；见对应工单|

完整 140 张浏览器截图只保存在原验收机器的本地 `TestResults/ui26/live`，未提交到 Git；仓库保留 5 份结果 JSON 和 13 张独立夹具 PNG。历史失败/诊断样本（N01 2520、2530）保留在原位置，未用最终通过结果覆盖。

## AI 参与、人工修改与验证

下表按实际模块列出代理参与与人工/独立验证。现有提交记录没有把“人工手改代码”与“AI 提交后人工审查”分开计量，因此不虚构人工改码行数；人工责任体现在需求口径、授权、秘密管理、数据库操作与最终验收判断。

|模块|AI 参与|人工参与、修改与验证|
|---|---|---|
|解决方案、认证、RBAC、Cookie 会话|实现 `Graduation.sln`、认证与授权存储过程、密码与防伪、会话失效|用户确认 K01/K02 与范围；#24/#28 以独立账号、旧票据和数据库快照验证|
|批次、课题、目录与收藏|实现批次双窗、发布/编辑/撤回/提前关闭、目录范围与筛选、收藏|用户确认同机要求调整；#25/#26/#28 在真实 TEST 和浏览器验证|
|报名、名单、审核、退出、结果|实现报名提交/修改/撤回、PDF、名单、审核通过/不通过、原子联动、退出、我的毕设与指导名单|用户确认退出与异常更正口径；#23/#28 以并发、故障注入、页面与查库验证|
|联合指导与主指导移交|实现邀请、接受/拒绝、联指协同、退出/移除联指、事务内移交和留痕|#28/#48 在 TEST 核对主指导唯一性、旧权限收回和并发失败|
|权限点、日志、统一发布、统计与导出|实现权限启停与 `EffectivePermission`、操作日志、批次公布、退出记录、统计与 XLSX|#40/#41/#44/#45/#49/#50 离线与真实 TEST 验收；导出无新增第三方库|
|并发、安全、性能与界面|实现统一写锁、版本检查、错误映射、目录优化、12 条界面规范与响应式布局|#23/#24/#25/#26/#28 独立实测；用户授权 #25 使用远端 TEST|
|部署、打包与交付文档|实现部署器、Demo 种子、秘密目录、交付打包器、README、设计核对和许可证归档|数据库负责人执行获准的部署/查库；#29 洁净包验证；#30 离线复核；#31/#32 仍待人工|

提交记录核对：仓库历史包含初始选题与仓库初始化提交，以及代理工作流的实现提交；现有记录未区分代理提交后的人工审查或未提交手改，因此不虚报人工改码行数。提交者应能解释：一次审核通过为何同时保证唯一录取与名额、锁等待和 SQL 异常如何回滚、权限为何每次请求从数据库求值、以及 `Corrected` 与 `Exited` 的区别。

## 外部组件与许可证

按最终五个 `packages.lock.json` 审计，共有 17 个 NuGet 包：2 个直接依赖（`Microsoft.Data.SqlClient 8.0.0`、`Microsoft.Bcl.Cryptography 10.0.16`）和 15 个传递依赖。16 个包采用 MIT；`Microsoft.Data.SqlClient.SNI.runtime 8.0.0` 随附微软软件许可条款，不是 MIT，仅可随应用分发目标代码并须遵守包内条款，不得作为独立产品分发，分发时须保留原始许可与 `Microsoft.Data.SqlClient/8.0.0/NOTICE.txt`。

完整清单、上游地址、精确版本、原始 LICENSE/NOTICE 相对链接、哈希核验方法与特殊许可影响见 [third_party/README.md](third_party/README.md)。ASP.NET Core 与 .NET 10 共享框架由目标机器安装，不在 NuGet 锁文件内；本项目没有外部前端框架或第三方 Excel 库，XLSX 由共享框架的 `System.IO.Compression` 与 `System.Xml.Linq` 生成。

## 已知限制与未完成事项

- #27：尚未由 5 名首次使用者完成 N05 易用性试用，不计为通过。
- #31：尚未在第二台电脑按本 README 完整复现，不计为通过。
- #32：尚未完成第 16 周现场彩排、8 分钟演示和答辩，不计为通过。
- Demo 备份文件生成与还原演练尚未执行，须由数据库负责人按授权完成。
- 应用配置数据库连接后强制 HTTPS，数据库连接强制加密并校验证书；当前不支持 HTTP 明文或关闭数据库证书校验。
- 性能结果只适用于本次 Windows Web 主机到远端 SQL Server 的实测拓扑；不能外推到其他网络或更大数据量。
- 140 张完整浏览器截图未入库；可提交证据为结果 JSON 与 13 张独立夹具 PNG。
- `Graduation_Test` 的真实测试均使用独立学年、账号和题目夹具；部署到新环境前须重新确认目标库空闲与授权范围。
- 代码审查修复涉及的数据库迁移（`030`、`091`、`103`、`105`、`106`）以及撤回课题后 `LeaveJoint`/`RemoveJoint` 拒绝、顺序窗口、统计分页导出和结果分页仍待主会话在 `Graduation_Test` 复测。
- 最终交付包及 SHA-256 须在主会话冻结最终提交后重新运行 `./tools/New-Delivery.ps1` 生成并补记；`Graduation-21c376350ef5.zip` 只是历史记录。
