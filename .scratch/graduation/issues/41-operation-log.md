# 41: 按操作者与对象查询关键操作

**What to build:** 管理员可按操作者、时间、动作和对象检索关键授权、报名、审核、退出及课题变更记录。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** in-progress · offline implementation complete, TEST verification pending

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　A7 · T2 · T3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 41](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望查找关键业务动作的历史，以便还原一次变更由谁在何时完成。

## 验收条件

- [ ] 成功变更与业务记录可对应，事务回滚不能形成虚假成功记录。列表支持分页与空态。
- [ ] 仅有查询权限者可读。日志不含密码、令牌或陈述全文。原有课题撤回与退出留痕独立可用。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 实现与离线验证

- 新增 `database/101-audit-log.sql`：建立只含操作者、UTC 时间、固定动作码、对象类别和对象 ID 的日志表；增加 `audit.read` 并只为初始管理员角色授予；新增分页查询过程，按操作者、时间、动作和对象筛选。应用数据库用户仅获查询过程的 `EXECUTE`。
- 在账号新建/启停/重置、角色新建/修改/权限配置、用户角色变更、报名提交/撤回、审核通过/不通过、办理退出、课题编辑/撤回原事务内写固定动作码和对象 ID。日志插入在业务更新之后、`COMMIT` 之前，未写密码哈希、陈述、理由或令牌。既有课题撤回字段与退出字段未更改。
- 新增只读 `/audit-log` 页面，独立按 `audit.read` 控制；含操作者、时间、动作、对象筛选、分页和全局/筛选空态。查询权不复用账号、报名或审核操作权限。
- Windows / .NET SDK 10.0.401：`dotnet build Graduation.sln -c Release --no-restore`，6 个项目，0 错误、0 警告。`dotnet run --project tests/Graduation.Tests/Graduation.Tests.csproj -c Release -- --audit-log-http` 通过，覆盖只读权限与业务授权隔离、查询筛选/分页/空态，以及 SQL 源文件中所有目标写入在提交前写审计行和查询字段脱敏。
- Release 离线回归通过：无参数套件；`--roles-http`、`--menu-http`、`--catalog-http`、`--exit-history-http`。`--deployment-plan database Graduation_Test` 确认扩展序列将 `101-audit-log.sql` 排在 `102-exit-history.sql` 之前，`101` 末批绑定应用登录。没有连接或修改任何数据库。上述测试使用内存认证/查询夹具，SQL 检查是源码顺序检查，不代表 SQL Server 已部署或实测。

**真实 TEST 验收（待数据库代理执行）**　将 `database/101-audit-log.sql` 按 `GO` 批次、每个脚本单独事务，部署在既有扩展脚本序列中（自动部署计划会将 101 排在 102 之前），末批绑定现有受限应用用户。验证重复部署、只新增 `dbo.AuditLogList` 的 EXECUTE、`audit.read` 初始仅授予管理员角色、查询权限不能执行业务写过程；再以 TEST 中授权的账号实际创建/更新授权、提交与撤回报名、通过/不通过审核、办理退出、编辑/撤回课题，核对各成功动作均有对应日志，故意回滚或触发失败不留成功行，按操作者/时间/动作/对象筛选与分页/空态正确，并确认既有退出及课题撤回记录仍独立可读。此项尚未执行，两个验收条件保持未勾选。

### 2026-12-16 · 合并最新集成与回归复核

- 已将 `codex/graduation-integration`（`81cc3c22aac2ef8d6e848af75f3b0695144584e2`，包含 #36 PDF 与 #42 提前关闭课题）合入本票分支。合并无需手工解决冲突；#41 审计实现及 `database/101-audit-log.sql` 保留，#42 的 `database/098-t42-close-topic.sql` 和 `LoginTests` 测试入口同时纳入。
- Windows / .NET SDK 10.0.401：`dotnet build Graduation.sln -c Release --no-restore` 成功，6 个项目，0 错误、0 警告；`dotnet run --project tests/Graduation.Tests/Graduation.Tests.csproj -c Release --no-build` 默认离线套件通过，包含 #41 与 #42 覆盖；单独运行 `--audit-log-http` 通过。
- `database/101-audit-log.sql` SHA-256 仍为 `49981B119F9213F61E52890D1FC6D11883675FB76A165DE046655BC68BBCA7E4`，本次未修改迁移。`git diff --check` 通过。未连接数据库，真实 TEST 验收和两项验收条件状态不变。
