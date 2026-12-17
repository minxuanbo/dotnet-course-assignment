# 41: 按操作者与对象查询关键操作

**What to build:** 管理员可按操作者、时间、动作和对象检索关键授权、报名、审核、退出及课题变更记录。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　A7 · T2 · T3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 41](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望查找关键业务动作的历史，以便还原一次变更由谁在何时完成。

## 验收条件

- [x] 成功变更与业务记录可对应，事务回滚不能形成虚假成功记录。列表支持分页与空态。
- [x] 仅有查询权限者可读。日志不含密码、令牌或陈述全文。原有课题撤回与退出留痕独立可用。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 实现与离线验证

- 新增 `database/101-audit-log.sql`：建立只含操作者、UTC 时间、固定动作码、对象类别和对象 ID 的日志表；增加 `audit.read` 并只为初始管理员角色授予；新增分页查询过程，按操作者、时间、动作和对象筛选。应用数据库用户仅获查询过程的 `EXECUTE`。
- 在账号新建/启停/重置、角色新建/修改/权限配置、用户角色变更、报名提交/撤回、审核通过/不通过、办理退出、课题编辑/撤回原事务内写固定动作码和对象 ID。日志插入在业务更新之后、`COMMIT` 之前，未写密码哈希、陈述、理由或令牌。既有课题撤回字段与退出字段未更改。
- 新增只读 `/audit-log` 页面，独立按 `audit.read` 控制；含操作者、时间、动作、对象筛选、分页和全局/筛选空态。查询权不复用账号、报名或审核操作权限。
- Windows / .NET SDK 10.0.401：`dotnet build Graduation.sln -c Release --no-restore`，6 个项目，0 错误、0 警告。`dotnet run --project tests/Graduation.Tests/Graduation.Tests.csproj -c Release -- --audit-log-http` 通过，覆盖只读权限与业务授权隔离、查询筛选/分页/空态，以及 SQL 源文件中所有目标写入在提交前写审计行和查询字段脱敏。
- Release 离线回归通过：无参数套件；`--roles-http`、`--menu-http`、`--catalog-http`、`--exit-history-http`。`--deployment-plan database Graduation_Test` 确认扩展序列将 `101-audit-log.sql` 排在 `102-exit-history.sql` 之前，`101` 末批绑定应用登录。没有连接或修改任何数据库。上述测试使用内存认证/查询夹具，SQL 检查是源码顺序检查，不代表 SQL Server 已部署或实测。

**真实 TEST 验收（待数据库负责人执行）**　仅对 `Graduation_Test` 执行。部署前 `./Initialize-AuthDatabase.ps1 -Plan Graduation_Test` 复核顺序；再按 `001-auth-schema.sql` → `101-audit-log.sql` → 重部署 `010-role-permissions.sql`、`015-user-management.sql`、`025-user-roles.sql`、`050-applications.sql`、`055-withdraw-application.sql`、`060-roster-reject.sql`、`065-review-approve.sql`、`070-record-exit.sql`、`075-topic-change.sql`、`096-t36-application-pdf.sql`、`098-t42-close-topic.sql`。按部署器方式以 GO 分批、逐脚本事务运行，101 末批绑定受限应用登录。

- 用五个独立新密码产生 Identity hash，按 reader/business/admin/teacher/student 顺序赋给 `@FixtureHashes`，在 SSMS 执行 `tests/Graduation.Tests/Sql/AuditLogFixture.sql`。Fixture 会因目标库错误、哈希重复/已存在或 fixture41 命名空间非空而拒绝执行。reader 仅有 `audit.read`；business 仅有 `topic.catalog` 且不能查日志；admin 加入内置“管理员”角色；teacher 与 student 分别仅获得本验收所需的课题/审核/退出及目录/报名权限。
- 将五个相同明文密码写入权限受限的本机 JSON 秘密文件 `Passwords`，键为 `fixture41-reader`、`fixture41-business`、`fixture41-admin`、`fixture41-teacher`、`fixture41-student`，并填写 TEST 连接串。运行 `dotnet run --project tests/Graduation.Tests/Graduation.Tests.csproj -c Release -- --audit-log-sql <秘密文件绝对路径>`。
- 该命令使用 SQL store 和公共过程执行真实角色创建/改权、课题发布/编辑/撤回、报名提交/撤回、审核通过/不通过、退出；每次成功后由 reader 的 `SqlAuditLogStore` 按动作、对象和操作者核对总数与记录。还验证筛选分页/空态、business/student 拒绝、坏会话 SQL 拒绝、敏感元数据字段以及旧退出/撤题字段。回滚项在受限应用连接同一连接内 `BEGIN TRAN` 后成功调用 `dbo.SubmitApplication` 再 `ROLLBACK`，之后用公共报名/审计查询确认无业务变更和成功日志，不直接插入 AuditLog。
- 验收结束先保存结果，再于 SSMS 执行 `tests/Graduation.Tests/Sql/AuditLogFixtureCleanup.sql`；脚本按 2441 批次清除本次所有课题、报名、邀请及专业，删除 fixture41 账号作为操作者的日志、角色关系和角色，并清除五个账号及教师/学生资料。核对 `fixture41-%`、2441 和相关日志均无残留。

本次入口增加真实业务成功写入及逐条审计查询验证。TEST 仍须数据库代理实际部署、执行、保存证据并清理；本代理不连接数据库，故不勾选验收条件。

### 2026-12-16 · 补充 TEST 入口和隔离 fixture

- 已新增 `--audit-log-sql <本机秘密文件>`、`AuditLogFixture.sql` 与 `AuditLogFixtureCleanup.sql`。入口只接受初始目录为 `Graduation_Test` 的连接；fixture 使用独立 `fixture41-*` 用户、角色、批次、课题和报名。未连接数据库。
- Release 构建、默认离线套件和单独 `--audit-log-http` 通过。SQL 入口未执行，因为本任务禁止连接数据库。真实业务写覆盖仍待数据库负责人按上文完成，因此票状态和两个验收框均未更改。

### 2026-12-16 · 合并最新集成与回归复核

- 已将 `codex/graduation-integration`（`81cc3c22aac2ef8d6e848af75f3b0695144584e2`，包含 #36 PDF 与 #42 提前关闭课题）合入本票分支。合并无需手工解决冲突；#41 审计实现及 `database/101-audit-log.sql` 保留，#42 的 `database/098-t42-close-topic.sql` 和 `LoginTests` 测试入口同时纳入。
- Windows / .NET SDK 10.0.401：`dotnet build Graduation.sln -c Release --no-restore` 成功，6 个项目，0 错误、0 警告；`dotnet run --project tests/Graduation.Tests/Graduation.Tests.csproj -c Release --no-build` 默认离线套件通过，包含 #41 与 #42 覆盖；单独运行 `--audit-log-http` 通过。
- `database/101-audit-log.sql` SHA-256 仍为 `49981B119F9213F61E52890D1FC6D11883675FB76A165DE046655BC68BBCA7E4`，本次未修改迁移。`git diff --check` 通过。未连接数据库，真实 TEST 验收和两项验收条件状态不变。

### 2026-12-16 · 合并 a68888f 与修复建表顺序

- 合并 `codex/graduation-integration` 指定提交 `a68888f204415d5ee8bdbead3a629e7cacd9d3a3`，包含 #38/#46/#49；`LoginTests.cs` 的无参数离线调用冲突已解决，保留双方测试调用。
- 根因修复：将原 `101-audit-log.sql` 中 AuditLog 表及两个索引的幂等 DDL 移至 `001-auth-schema.sql` 现有 Account 建表块之外；重跑 001 时也会补建缺失表。101 不再建表，只保留 `audit.read` 配置、`AuditLogList` 和应用登录授权。
- 回归检查发现 #42 的 `098-t42-close-topic.sql` 覆盖 `SubmitApplication` 时漏掉 `application.submit` 日志；已在成功插入报名后、事务提交前恢复审计写入。离线断言现在检查 001 建表位置、101 无重复 DDL、所有 `INSERT dbo.AuditLog` 脚本排序和最终有效的报名过程。
- Windows / .NET SDK 10.0.401：`dotnet build Graduation.sln -c Release --no-restore` 成功，6 项目、0 警告/错误；Release 测试宿主无参数、`--roles-http`、`--menu-http`、`--catalog-http`、`--exit-history-http`、`--audit-log-http` 及 `./tests/Test-DeploymentPlan.ps1` 全部通过。没有连接数据库。

**TEST 部署与真实验收仍待数据库代理完成；验收项不勾选。** 在授权的 `Graduation_Test` 按顺序部署并检查：先 `database/001-auth-schema.sql`（创建 AuditLog 表及索引），再部署 `database/101-audit-log.sql`，随后重部署 `010-role-permissions.sql`、`015-user-management.sql`、`025-user-roles.sql`、`050-applications.sql`、`055-withdraw-application.sql`、`060-roster-reject.sql`、`065-review-approve.sql`、`070-record-exit.sql`、`075-topic-change.sql`，以及最终覆盖报名过程的 `096-t36-application-pdf.sql`、`098-t42-close-topic.sql`。需按部署器要求对每个脚本分 GO 批、同脚本事务执行；101 末批绑定受限应用登录。部署前使用 `./Initialize-AuthDatabase.ps1 -Plan Graduation_Test` 核对计划；执行前由数据库代理确认目标及独占窗口。尚未交付 `--audit-log-sql`、独立 `AuditLogFixture.sql` 与清理脚本，真实业务动作覆盖、回滚实测和清理验证均未完成，不能据此勾选验收。

### 2026-12-16 · 合并 3e7784b 与冲突后离线验证

- 将 `codex/graduation-integration` tip `3e7784b`（含 #44 结果公布/PDF、#39 核心对象维护、#47 移除联指）合入本分支原 tip `356359b`。`Program.cs` 同时保留 Audit/Results 的 using 和 Store 注册；`LoginTests.cs` 同时保留 #41 审计与 #44 结果公布的离线调用。
- 自动合并后的 `096-t36-application-pdf.sql` 中 `SubmitApplication` 丢失了 `application.submit` 审计写入；已在 `Application` 插入后、`COMMIT` 前恢复，并扩展 `AuditLogHttpTests` 检查 `050`、`096`、`098` 三份 `SubmitApplication` 定义。核对 `098` 同时保留 #42 提前关闭、#44 结果隐藏、#47 隐藏主指导及 #41 审计；`099` 最终 `MyApplications` 同时保留 #43 `Corrected` 与 #44 待公布/禁报逻辑；`001` 的 AuditLog 幂等建表与 `101` 的授权/查询职责未变。
- 修复 `AuditLogHttpTests` 中 `roles.SaveAsync` 的重载歧义（原调用会命中权限保存重载并产生 CS8625），改为命名参数调用角色保存重载。
- Windows / .NET SDK `10.0.401`：`dotnet build Graduation.sln -c Release` 成功，6 个项目、0 错误、0 警告；无参数离线套件通过；单独 `--audit-log-http`、`--remove-joint-check`、`--correction-http`、`--favorites-http`、`--exit-history-http`、`--menu-http`、`--catalog-http`、`--roles-http` 均通过；`./tests/Test-DeploymentPlan.ps1` 通过；`--deployment-plan database Graduation_Test` 离线生成 35 个脚本；`git diff --check` 通过。
- 部署计划中 `050-applications.sql` 仍排在 `096-t36-application-pdf.sql` 之前；若目标库尚未具备 #36 的 `Application.PdfKey`，主代理需确认先补列或按既有 #36 迁移顺序处理。本次未连接或修改任何数据库；TEST 部署与 `--audit-log-sql` 真实验收仍待主代理执行，两项验收框保持未勾选。

### 2026-12-16 · 真实 TEST 验收完成

- 在 `Graduation_Test` 按部署计划部署 `001-auth-schema.sql`、`101-audit-log.sql`、`010/015/025/050/055/060/065/070/075/096/098`，并在 `098` 之后以 self-managed 模式补部署 `099-admission-correction.sql`，恢复 `ApplicationRoster` 的更正与 PDF 返回列。
- 夹具首次执行暴露 `@People.Login` 与 `Role.Name` 的数据库排序规则冲突，已为临时表及角色连接补齐显式排序规则；验收入口改用受限应用可调用的 `AuditLogList` 返回列验证脱敏字段，并用真实撤回/退出结果核对原有 `WithdrawnAt`、`ExitedAt`、`ExitReason` 字段。数据库只读查询确认 `AuditLog` 实际列为 `Id/OperatorId/OccurredAt/ActionCode/ObjectType/ObjectId`，不含 `Password/Token/Statement`，`Application.ExitedAt` 与 `Topic.WithdrawnAt` 均存在。
- 重新装夹具后执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --audit-log-sql <本机秘密文件>` 通过：`PASS #41 TEST SQL 实际角色、课题、报名、审核、退出写入及日志对应；回滚、拒绝、返回字段和旧字段检查通过。` 覆盖真实角色/权限、课题发布/编辑/撤回、报名提交/撤回、审核通过/不通过、办理退出，以及 `SubmitApplication` 外层回滚不产生成功日志。
- 验收后执行 `AuditLogFixtureCleanup.sql`，`inspect` 核对 `other_sessions=0 other_transactions=0 other_open_tran=0`，计数恢复为 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`。本次证据来自真实 `Graduation_Test`，未写入凭据。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- `database/030-topics.sql` 的统一写锁超时从 30000 ms 收敛为 3000 ms；所有包含 `INSERT dbo.AuditLog` 的过程均先以 `Graduation.Write.v1` 排他事务锁且超时 3000 ms 取得写锁，再写审计。`AuditLogHttpTests` 新增逐过程静态契约断言，扫描全部审计写入脚本并拒绝其他显式超时；`TransferLeadOfflineTests` 同时核对移交过程的 3000 ms 锁。
- 操作日志页面保留筛选分页，并新增 `role="status"` 的隐藏“正在加载…”节点；时间统一以 `BeijingTime` 显示为北京时间 `yyyy-MM-dd HH:mm`。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0，`--audit-log-http` 退出码 0，全部 PASS。
- 未连接数据库。待主会话在 `Graduation_Test` 重部署受影响的 `030` 及审计写入脚本后，复跑 `--audit-log-sql <本机 TEST 应用秘密配置>`、锁等待验证和页面无缓存/加载节点检查。

### 2026-12-17 · 最终 TEST 复测完成

- 通过受保护事务执行器部署最终 `database/030-topics.sql`，SHA-256 `C98873A3251763696B883CEDCF468B1F07F61C6BD1466B750B1D9F2618843114`。受保护夹具入口生成 5 个独立 Identity 散列并执行 `AuditLogFixture.sql`。
- `--audit-log-sql` 退出码 0，输出 `PASS #41 TEST SQL 实际角色、课题、报名、审核、退出写入及日志对应；回滚、拒绝、返回字段和旧字段检查通过。`
- 随后执行 `AuditLogFixtureCleanup.sql`。收尾查询确认 `other_sessions=0`、`other_transactions=0`、`other_open_tran=0`，账号、角色、批次与业务表计数恢复基线，无 `fixture41-*` 残留。离线 `--audit-log-http`、默认套件和 Release 构建同时通过。
