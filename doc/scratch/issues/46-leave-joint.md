# 46: 联指自行退出联合指导

**What to build:** 联指确认离开自己参与的课题，主指导和其他联指照常管理。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　F3 · R8 · R9  
**验证**　按下列验收条件留证  
**关联**　[用户故事 46](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为联合指导教师，我希望结束本人在某题的联合指导关系，以便让管理权限与实际参与情况一致。

## 验收条件

- [x] 只有本人有效联指关系可结束，记录结束时间并保留历次办理人。主指导不能借此离任。
- [x] 原联指刷新后失去本题管理权，旧页面写入被拒。学生指导组同步更新，其他课题不受影响。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 实现与离线验证

从集成 `181b89b` 开工；提交前再次合入本地 `codex/graduation-integration`（仍为 `181b89b`，无冲突），功能提交 `7aa66be198533a54112429c41912b8b477ede6c9`。Windows，.NET SDK 10.0.401。

- [增量脚本 103](../../../database/103-leave-joint.sql)（SHA-256 `D76A87B55CF156BE311FC952FF30F933476AFD50CDA936D1ADD3CEB948808199`）按 GO 分为表结构、收件箱、退出过程和末批授权四批，同一部署事务执行并绑定 `@AppLogin`。`dbo.Invitation` 增加 `EndedAt`、`EndedBy`（外键教师）和 `EndReason`；`CK_Invitation_Handling` 允许 `Ended` 且保留 `HandledAt`，`CK_Invitation_End` 约束只有 `Ended` 可带三项结束留痕、原因非空且结束时间不早于接受时间。重复执行只重建同一约束并 `CREATE OR ALTER` 过程，不重置数据。
- `dbo.LeaveJoint` 先取得 `Graduation.Write.v1` 排他事务锁，再核对账户启用、未要求改密、会话版本、有效 `invite.respond` 权限、本人为指定邀请的被邀人且当前不是本题主指导；只更新指定 `Accepted` 行，要求 8 字节 RV 精确匹配，保留 `HandledAt`，写入当前 UTC、`EndedBy=本人` 和原因“本人退出联合指导”。权限或主指导调用返回 51700，状态或版本冲突返回 51801；既有 [SqlTopicStore](../../../src/Graduation.Infrastructure/Topics/SqlTopicStore.cs) 映射为 403/409。
- [收件箱控制器](../../../src/Graduation.Web/Controllers/InboxController.cs) 新增 `POST /me/invitations/{id}/leave`，要求已登录、`invite.respond`、防伪令牌、确认标记和 16 位十六进制版本，并保留筛选与分页重定向。[收件箱视图](../../../src/Graduation.Web/Views/Inbox/Index.cshtml) 对有效联指显示退出入口；结束后显示“已结束”、原接受时间、结束时间、办理人和原因。主指导即使夹具中存在历史 `Accepted` 行也不显示入口。邀请进度将 `Ended` 标为“已结束”。
- 结束只把该行转为 `Ended`，既有 `TopicScope`、目录、详情、`MyResult` 和 `MyAdvisees` 均只认 `Accepted`，因此原联指自动失去该题管理权和指导组展示；原行仍在，唯一有效邀请索引不再占用该教师，主指导可重新邀请。其他题的接受关系与权限不变。
- [端到端测试](../../../tests/Graduation.Tests/LeaveJointHttpTests.cs) 与 [TEST 夹具](../../../tests/Graduation.Tests/Sql/LeaveJointFixture.sql)（SHA-256 `263AA8F361C836D1CD56ED6E0E5FDC51BD31A023AAE1F7F497050C3034856614`）覆盖双会话并发退出、旧页面通过/拒绝/退出均 403、旧退出表单重放 409、主指导/非本人/学生/停用/待改密/无权限/旧会话/待响应/旧 RV 拒绝、接受与结束留痕、重邀候选、学生指导组及联指名单同步更新，以及同账号在乙题继续办理。
- TDD 先新增匿名退出断言，无库运行得到 404 红灯；接入最小路由与实现后返回 401。执行 `dotnet restore Graduation.sln --source third_party -p:NuGetAudit=false`、`dotnet build Graduation.sln -c Release --no-restore`，0 警告、0 错误。`dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll` 无参数 26 项、`--roles-http` 1 项、`--menu-http` 3 项、`--race-check` 1 项通过；`./tests/Test-DeploymentPlan.ps1` 2 项通过；`node --check src/Graduation.Web/wwwroot/js/invitations.js` 通过。当前 Release 测试宿主 SHA-256 为 `7728D757F64018A5DE4F57C361946B3E57394C2A5E5E3F21EEA94B20A3D25056`。
- 离线运行 `--deployment-plan database Graduation_Test` 已确认 `103-leave-joint.sql @AppLogin=4`，即末批绑定授权。本工作树未连接数据库，以下真实 TEST 项尚未执行，两项验收都不勾选。

### 2026-12-16 · 真实 TEST 数据库验收（待指定 db agent 执行）

凭据沿用指定 db agent 本机受 ACL 保护的既有 `Graduation_Test` 秘密文件：`$deploymentPath` 为部署身份 JSON（若只在内存提供，按工具约定将单条 JSON 经 stdin 传入），`$appPath` 为受限应用身份 JSON（含 `ConnectionString` 与九个测试口令）。秘密内容或具体路径值不写入仓库和报告，由 db agent 在自己的进程中注入；验收只允许 `Graduation_Test`。

1. 独占确认后，部署者在仓库根目录执行 `./Initialize-AuthDatabase.ps1 -Plan Graduation_Test` 核对 103 排序，再执行 `./Initialize-AuthDatabase.ps1 -DeploymentSecretPath $deploymentPath -AppSecretPath $appPath`（或仅将 103 的五段 GO 批次置于同一事务，末段绑定 `@AppLogin`）。同参数再执行一次 103 验证幂等。核对新增两列、外键与两项 CHECK、`InvitationInbox`/`LeaveJoint` 可执行，受限应用仍无表 DML 权限。
2. 仅由部署者用 `$deploymentPath` 在空闲的 `Graduation_Test` 执行 `tests/Graduation.Tests/Sql/LeaveJointFixture.sql`。脚本自带事务并要求 2646 学年及 `fixture46-` 账号未占用；`@FixtureHashes` 绑定由本机 T01 测试口令生成的 8 条独立随机盐 Identity 散列。该夹具会一次性结束甲题关系并在乙题办理拒绝，不用于重复运行。
3. 用 `$appPath` 执行真实 HTTPS 与 SQL 验收：`dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll --leave-joint-sql $appPath`。预期退出码 0，并输出过程权限/RV 51700/51801、双会话 303+409、旧页三写入 403、学生指导组同步更新及乙题仍可办理等 PASS。
4. 测后由部署者只读核对：甲题邀请为 `Ended` 且 `HandledAt` 保持原接受值，`EndedAt` 非空且不早于 `HandledAt`，`EndedBy` 为联指账号，`EndReason=N'本人退出联合指导'`；乙题仍为 `Accepted`；所有验收连接和事务释放后再勾选本票。

### 2026-12-16 · #46 SQL 部署修复（离线）

基于数据库代理报告的 TEST 错误 SQL 207（批次 1 第 23 行），在三列幂等添加后插入 `GO`，使外键和 CHECK 约束在下一批编译。离线核对拆分为 5 批：列批不含约束、过程或登录变量；约束位于第 2 批；仅末批绑定 `@AppLogin`。部署计划输出 `103-leave-joint.sql @AppLogin=5`，部署器仍在一个外层事务中顺序执行各批。夹具专业名改为固定前缀加 GUID，避免 `UQ_Major_Name` 冲突且不读取或清理无关数据。

- Release 构建：`dotnet build Graduation.sln -c Release --no-restore`，通过，0 警告、0 错误。
- 离线验证：测试宿主无参数（29 项）、`--roles-http`、`--menu-http`、`--race-check`、`./tests/Test-DeploymentPlan.ps1` 及 103 部署计划检查均通过；SQL 批次静态边界检查通过。
- 本次未连接数据库，未运行真实 SQL 夹具或部署；两项验收继续保持未勾选，等待数据库代理在 TEST 部署、幂等重跑并验收。

### 2026-12-16 · 实现者收尾与 TEST 验收

随后数据库代理已在 TEST 完成真实部署和端到端验收；以下记录取代上一节“等待数据库代理”的状态。本次 worktree `codex/graduation-46` 合入 `codex/graduation-integration`（合入前 `81cc3c22aac2ef8d6e848af75f3b0695144584e2`，含 #36/#42）。唯一冲突在 `tests/Graduation.Tests/LoginTests.cs` 的无效参数提示，合并后保留双方测试开关，包括 `--leave-joint-sql`、`--close-topic-sql`、`--statement-sql` 和 `--pdf-sql`。

- TEST 部署核验：`database/103-leave-joint.sql` SHA-256 `383561219966B13668B8CFA9B652B03D4C8B3FC31D1D8676E7F420FA577FE026`；5 个 GO 批次在一个外层事务中部署并成功重跑，只有末批绑定 `@AppLogin`。`EndedAt`、`EndedBy`、`EndReason` 三列、`FK_Invitation_EndedBy`、`CK_Invitation_End`、`dbo.LeaveJoint` 和应用身份 EXECUTE 授权均存在。
- TEST 夹具使用 8 个独立盐值 Identity 散列，成功运行一次。Release `--leave-joint-sql` 退出码 0，4 组验证通过：无效身份/权限/旧会话/主指导调用以 51700 拒绝；待处理或版本冲突以 51801 拒绝；双会话并发退出得到且仅得到 303+409，旧表单重放为 409；收件箱保留接受与结束历史并移除退出入口，主指导进度显示已结束且可重邀。刷新后原联指失去详情、名单和目录访问，旧页面批准/拒绝/退出写入均为 403；学生指导组已更新，同账号仍可管理另一课题。
- 早先一次 TEST 断言失败源于测试断言回显搜索输入的缺陷，已在 `32d0246` 修正并重跑通过。清理后基线计数恢复为 batches=94、accounts=1595、teachers=103、students=1494、roles=58、majors=28、topics=4618、applications=32178、invitations=287；无夹具残留，也无其他会话或事务。
- 合并后本机验证：Windows，.NET SDK 10.0.401；`dotnet build Graduation.sln -c Release` 通过，6 个项目、0 警告、0 错误。`dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll` 无参数离线套件通过，34 项。上述 TEST 数据库证据由数据库代理提供；本次实现者收尾未连接数据库。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- 根因修复：`database/103-leave-joint.sql` 的 `InvitationInbox` 计算 `CanLeave` 时要求课题 `State = 'Published'`，`LeaveJoint` 的权限复核和实际更新也同时要求已发布；课题撤回后收件箱不再提供退出入口，直接过程调用以 51700 拒绝、旧页面提交返回 403，邀请关系保持不变。
- `ReviewContractTests.OfflineContracts` 静态断言 103 在收件箱、授权与写入三处均检查 `Published`；`LeaveJointHttpTests.RunSqlAsync` 末尾新增撤回乙题后检查 `CanLeave=false`、页面无 `/leave`、直接过程和旧页面写入拒绝、邀请仍为 `Accepted` 的最小回归。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0，全部 PASS。
- 未连接数据库，新增的撤回后断言尚未在真实 TEST 执行。待主会话重部署新的 `103`，按既有一次性夹具流程重新准备独立数据，再运行 `--leave-joint-sql <本机 TEST 应用秘密配置>` 并核对末尾新增的撤回拒绝 PASS 及无残留。

### 2026-12-17 · 最终 TEST 复测完成

- 在 `Graduation_Test` 部署最终 `database/103-leave-joint.sql`，SHA-256 `78E709F41DC788F8F16C18AC37C1E4B7B5E5F9B091CE013A5146DDC9C7D05AB8`。`--leave-joint-sql` 的 5 组检查全部 PASS，包含撤回课题后隐藏退出入口、直接过程调用返回 `51700`、旧页面提交返回 `403`、邀请状态和版本保持不变。
- `LeaveJointHttpTests.RunSqlAsync` 改用真实主指导身份调用 `ReadEditAsync` 与 `WithdrawAsync` 撤题，并通过公共 `InboxAsync` 核对状态与版本。测试不再以受限应用登录直写 `Topic` 或直读 `Invitation` 基表，产品最小权限保持不变。
- 学年 `2646`、随机验收专业、`fixture46-*` 账号、角色及关联行均已清理。收尾查询确认会话和事务为 0，计数恢复基线。
