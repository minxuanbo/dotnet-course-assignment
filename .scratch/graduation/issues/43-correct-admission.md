# 43: 管理员对异常录取作留痕更正

**What to build:** 为选做的异常更正提出保留历史禁报的处理口径，并核实其对当前归属及名额的影响。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　功能 D3 · R5 · R7 · K02  
**验证**　按下列验收条件留证  
**关联**　[用户故事 43](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望在异常时更正错误录取，以便保留原始事实和追溯依据。

## 验收条件

- [x] 先记录扩展后的状态转换及 R5 解释。建议保留首次通过时间及所有失效历史，另记原结果、更正人、时间与原因。绝不借此开放学生自行退出。
- [x] 仅管理员获专门授权并确认后可更正有效录取，原记录保留。重复更正不重复释放，人数、名单和个人归属一致。
- [x] 把更正与正常退出区分展示。若处理口径尚未确定，保持该选做入口关闭并列明待定项。

## 扩展口径

- 报名状态机新增 `Corrected`（已更正），仅允许 `Approved → Corrected`。操作须由持有 `admission.correct` 的管理员确认并填写非空理由；`ReviewedBy`、`ReviewedAt`、首次通过时间 `ApprovedAt` 和原报名记录全部保留。`Application` 追加更正人、更正时间和更正理由，`AdmissionCorrection` 以唯一报名编号保存原状态、原通过时间及本次更正记录；其他状态不得进入 `Corrected`。
- `Exited`（已退出）仍只由本题教师在核实线下沟通后办理，`Corrected` 只表示管理员异常更正。两者使用独立权限、字段、入口和展示文案；学生端仍不提供退出或更正入口。
- **R5 解释**：更正只撤销当前有效归属，不抹除“曾经通过”的事实。`ApprovedAt` 原值及 `UX_Application_EverApproved` 唯一索引继续保留，因此已更正学生仍跨批次禁报；当时因其他课题通过而失效的志愿保持失效，不因更正而恢复。
- **R7 解释**：`TopicCounts` 仍只统计 `Pending` 与 `Approved`。`Approved → Corrected` 使本题已通过人数减一、释放一个名额，只发生一次；重复或并发更正必须拒绝，不能重复释放。已更正的报名不再属于当前有效录取或教师当前指导名单。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 实现与无库验证（真实 TEST 待验）

**代码状态**　分支 `codex/graduation-43`，起点 `181b89b913bbb3f03982a8391246360abc4220a6`。实现提交 `854d9c7e6b3180698a8e4285aa8bad5545863251`；已合并最新 `codex/graduation-integration` `630222915009ef688cf448cd0d98962fb196b986`（含 #45），合并提交 `e812769d071ffa0a38603fdf85426a74f3cd1220`。本轮未连接数据库、未输出秘密，未向集成、远端或其他工作树写入。

**实现范围**　新增 `admission.correct`，只在首次引导时授予管理员角色，重跑不撤销后续调整。管理员入口 `/admissions` 与提交 `/admissions/{id}/correct` 均校验数据库侧会话、有效权限、显式确认、1–500 字理由及报名 RV；页面列出当前有效录取、已更正记录和全部记录，显示首次通过、原审核人及更正留痕，仅当前 `Approved` 行提供带二次确认的理由表单。`CorrectAdmission` 在 `Graduation.Write.v1` 写锁内只接受 `Approved → Corrected`，同一事务改状态并插入以 `ApplicationId` 唯一的 `AdmissionCorrection`；重复、过期或并发更正返回冲突且不再次释放名额。`ReviewedBy`、`ReviewedAt`、`ApprovedAt`、原报名及 `AdmissionCorrection` 保留；`UX_Application_EverApproved` 与 `TopicCounts` 口径不变，已更正学生仍受 R5 跨批次禁报，其他待审不自动录取，原失效志愿不恢复。学生我的毕设/我的报名与教师名单分别显示“已更正”和“已退出”，已更正行无退出或撤回入口。

**脚本与测试文件**　[database/099-admission-correction.sql](../../../database/099-admission-correction.sql)（SHA-256 `977B663FD8EF48AEC6055CCD30195AF12186072B25E54CB8BD44DA842049E2F9`）共 7 个 `GO` 批次，约定同一连接和事务执行，仅末批绑定 `@AppLogin`，只新增两个过程的 `EXECUTE`。真实 TEST 配套夹具 [AdmissionCorrectionFixture.sql](../../../tests/Graduation.Tests/Sql/AdmissionCorrectionFixture.sql)（SHA-256 `7406F46D1A1CC823C7480748409E49608544D800D9CDF7FAA0B09BB05FE8A1A7`）；测试源码 [AdmissionCorrectionHttpTests.cs](../../../tests/Graduation.Tests/AdmissionCorrectionHttpTests.cs)（SHA-256 `BB3345BA12217182CA2D2038063D9B998BAF106D3CBF7889E0FB5082DBA5E996`）；本轮 Release 测试程序集 `Graduation.Tests.dll`（SHA-256 `89F882AC74EB6227DAD4989618F6585E50DC58F2713F73D30EAE3905D15893A1`）。

**本轮实测**　Windows，.NET SDK `10.0.401`，共享 ASP.NET Core `10.0.12`。清洁后 `dotnet build Graduation.sln -c Release --no-restore` 为 6 个项目、0 错误、0 警告。合并 #45 后的 Release 测试程序集无库结果：无参数 30 项、`--correction-http` 6 项、`--exit-history-http` 4 项、`--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项、`--race-check` 1 项（仅复核既有竞争证据，本轮未重跑真实并发）全部通过；`node --check src/Graduation.Web/wwwroot/js/application-confirm.js` 通过。`--correction-http` 覆盖仅授权账号可见入口、学生/教师 403、当前录取列表与二次确认表单、空白/超长/未确认/坏版本 400、303 保留筛选且只提交会话操作者与显式参数、冲突 409、数据库不可用 503、撤权后立即隐藏并拒绝，以及学生/教师页面区分“已更正”和“已退出”并保留原审核与理由。`--deployment-plan database Graduation_Test` 确认 `092` 后为 `099-admission-correction.sql @AppLogin=7`，随后 `102-exit-history.sql @AppLogin=2`，仅各自末批绑定。

**真实 TEST 验收（待执行）**　由部署方仅在隔离 `Graduation_Test`、`092` 之后按 `GO` 在同一连接和事务部署 `099-admission-correction.sql`（当前集成会接着部署 `102`），末批绑定现有受限应用数据库用户；再执行同一脚本一次确认重复部署幂等且不重置后续撤权。首次部署核对：`admission.correct` 只新增一次并初始授予管理员角色，受限应用用户仅新增 `dbo.AdmissionCorrectionList`、`dbo.CorrectAdmission` 的 `EXECUTE`，无基表权限。随后仅由部署方单轮执行一次 `AdmissionCorrectionFixture.sql`，参数 `@FixtureHashes nvarchar(max)` 为用既有受限配置的 `T01` 测试口令生成的 5 个独立随机盐 Identity 哈希组成的 JSON 数组（沿用 #03/#15 方式，不输出秘密）；夹具只允许 `Graduation_Test`，新增 `fixture43-*` 与 2243、2343 学年，已有保留学年或账号会拒绝。该夹具仅适用于单轮，验收后目标录取已是 `Corrected`，不能直接用同一现场再次通过 `--correction-sql`。

凭据沿用主会话持有的既有本机受限应用配置文件路径，即下例 `$appPath`，其中需包含 `Graduation_Test` 连接串及 `Passwords.T01`（真实路径和口令不入库，本轮未获得新的具体路径）：

```powershell
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --correction-sql $appPath
```

该入口先断言连接库名为 `Graduation_Test`，再验证无效数据库会话读取/更正均返回 `51600`，并用真实 HTTPS 页面、真实数据库过程与夹具账号覆盖：无权限教师/学生 403、管理员可发现当前录取、非法理由/未确认版本不变、同版本并发恰一 `303` 与一 `409`、原审核/首次通过/唯一更正记录保留、持最新 RV 重复更正仍 `409`、已更正离开教师当前指导名单且不自动录取其他待审、名单显示 `0/1`、学生页明确区分“已更正”与“已退出”且无退出/撤回入口、教师名单区分更正记录与退出记录、R5 跨批次详情禁报及直报 409、补录原待审成功后仅占用释放的一个名额。真实库部署、重复部署幂等、权限与夹具、`--correction-sql` 全部验收断言及真实浏览器二次确认交互尚未在此实现子代理执行；待主会话/数据库代理回填证据前，三个验收项保持未勾选。

### 2026-12-16 · 合并集成与修复离线 TEST 查题失败

**合并**　已将 `codex/graduation-integration` `4ecf436634b5fb82d4b9f3c84e0d79da99834a24`（含 #36/#42/#46）合并到 `codex/graduation-43`，合并提交 `e2ab40049b749574854d967e319671ad0a319cb1`。冲突处保留录取更正和 PDF 名单字段，并在 #43 名单过程输出 `HasPdf`；接口替身同步扩展。未改产品页面链接行为。

**TEST 根因与修复**　`FindTopicAsync` 读取带 `q` 的目录结果，但匹配式要求详情链接在数字 ID 后立即闭合引号。目录链接会保留查询串，导致课题未匹配。正则现允许可选查询串，同时仍只捕获 `/topics/{id}`。

**离线验证**　Windows，.NET SDK `10.0.401`。`dotnet build Graduation.sln -c Release`：6 项目、0 错误、0 警告。以下均通过：`dotnet run --project tests/Graduation.Tests -c Release --no-build`、带 `--correction-http`、`--catalog-http`、`--menu-http`、`--exit-history-http`。本轮未提供或使用数据库连接配置，未连接数据库；真实 TEST 验收仍待部署方按上文流程执行。

### 2026-12-16 · 修复合并后 MyApplications 列契约遗漏

**根因与修改**　合并 #36 PDF 后，`SqlApplicationStore.MineAsync` 按 10 列读取个人报名结果，第 10 列为 `HasPdf`；`099-admission-correction.sql` 的最终 `dbo.MyApplications` SELECT 仍只有 9 列，致使 `/me/applications` 在 `reader.GetBoolean(9)` 抛错并返回 503。仅在最终 SELECT 追加 `CONVERT(bit, IIF(a.PdfKey IS NOT NULL, 1, 0)) AS HasPdf`，维持其余字段顺序、#43 的 `Corrected` 状态及 `CorrectedAt`/`CorrectionReason` 处理和原 `RV`。同时真实 HTTP 测试在既有页面断言前检查 `/me/applications` 返回 200，失败信息包含实际状态码与名称。

**列契约复核**　`MyApplications` 现输出 10 列，对应 reader 索引 0–9。#43 的 `ApplicationRoster` 输出 22 列，对应 reader 索引 0–21，`IsSelf`、`HasPdf`、更正管理员、`CorrectedAt` 和 `CorrectionReason` 均在预期位置；无需修改。未连接数据库。

**本地验证**　Windows，.NET SDK `10.0.401`。`dotnet build Graduation.sln -c Release`：6 项目、0 错误、0 警告。默认离线 `dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过；`dotnet run --project tests/Graduation.Tests -c Release --no-build -- --correction-http` 通过，包含新增的 `/me/applications` HTTP 200 检查及原业务断言。以上均为本地离线结果，不代表真实 TEST 验收。

**本轮 SHA-256**　`database/099-admission-correction.sql`：`6D3E735B65994B2646A088CCDFF7A725A9A65AF6A9CCE1D0A61E8D020A3B56AC`；`tests/Graduation.Tests/AdmissionCorrectionHttpTests.cs`：`C614A6EA05E460E6626F2F69FFEA5649F0571CC58517CA6FF60274618A81D2CB`；Release `Graduation.Tests.dll`：`27DF7F39F75243B071F965EC308AF3811F79F81BF4E85E669C69050599692D7C`。

**当时真实 TEST 状态：未完成（现已完成，见下方收尾）**　由于已部署脚本缺少 `HasPdf`，部署方需在隔离 `Graduation_Test` 按原授权流程重新部署本次新 SHA 的 `099-admission-correction.sql`：`092` 之后按 `GO` 在同一连接和事务执行，末批绑定现有受限应用数据库用户；随后按既有步骤再次部署一次以核验幂等及不重置后续撤权。之后仅执行一轮 `AdmissionCorrectionFixture.sql`，再运行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --correction-sql $appPath`。夹具单轮限制及安全要求沿用上文；此前未验证的真实库部署、幂等、权限、夹具、完整 `--correction-sql` 与浏览器确认验收仍须由部署方执行。本次没有勾选任何验收框，三个验收条件保持未勾选。

### 2026-12-16 · 合并集成与真实 TEST 验收收尾

**合并**　将 `codex/graduation-integration` `c9372f886cefe7da2002966de80199b533d3fb85` 合入 `codex/graduation-43`，合并提交 `d0ccf12ffcc441fdea3d9a0f48a9310d8df148fd`。冲突仅在 [主导航](../../../src/Graduation.Web/Views/Shared/_Navigation.cshtml) 和 [LoginTests.cs](../../../tests/Graduation.Tests/LoginTests.cs)，已同时保留 #43 录取更正与集成已有的 #38 收藏、#49 全局统计、#50 名单导出入口及测试命令；其余文件自动合并。

**真实 TEST 脱敏证据**　以下由数据库验收方在隔离 `Graduation_Test` 完成并回传，本轮收尾未再次连接数据库，也未输出凭据：

- 修正后的 [database/099-admission-correction.sql](../../../database/099-admission-correction.sql) SHA-256 为 `6D3E735B65994B2646A088CCDFF7A725A9A65AF6A9CCE1D0A61E8D020A3B56AC`，与仓库文件一致。
- `Graduation_Test` 以 self-managed 模式部署两次，均成功且幂等。
- `fixture 5` 建立隔离夹具；`--correction-sql` 真实 TEST 退出码 `0`，四项检查全部通过。
- 执行 `cleanup43.sql` 后运行 inspect，数据库恢复基线：`batches=94`、`accounts=1595`、`teachers=103`、`students=1494`、`roles=58`、`majors=28`、`topics=4618`、`applications=32178`、`invitations=287`。

**本地 Release 与离线验证**　Windows、.NET SDK `10.0.401`、PowerShell `7.7.0`。`dotnet build Graduation.sln -c Release` 通过：6 个项目、0 错误、0 警告。`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认离线回归 44 项通过；随后 `--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项、`--correction-http` 6 项、`--exit-history-http` 4 项、`--favorites-http` 6 项、`--race-check` 1 项全部通过；`pwsh -NoProfile -File ./tests/Test-DeploymentPlan.ps1` 2 项通过。以上本地验证未连接数据库，真实库结论以上述 TEST 脱敏证据为准。
