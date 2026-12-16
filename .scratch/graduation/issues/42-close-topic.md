# 42: 主指导提前关闭本题报名

**What to build:** 主指导确认关闭后，新报名立即被拒，已有待审仍能审核。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** ready-for-agent

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　B6 · R1 · R7 · P07 · P08  
**验证**　按下列验收条件留证  
**关联**　[用户故事 42](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为主指导，我希望将一个课题提前截止，以便停止新受理并保留已有待审记录。

## 验收条件

- [ ] 关闭只作用本题，不改批次、其他课题、历史状态和名额。联指和无关教师不能操作。
- [ ] 详情和列表展示提前停止受理。释放名额后仍保持关闭，直接提交也被拒。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 实现与离线验证

工作树 `C:\Users\ztrtommy\.codex\worktrees\graduation-42\dotnet-course-assignment`，分支 `codex/graduation-42`。实现提交 `83af38d`，已将集成 `181b89b` 合入为 `9dcdd1c`；两者均已在当前分支。复查未发现需追加修正的实现问题。

- [098 增量](../../../database/098-t42-close-topic.sql) 在 `Topic` 增加 `ClosedAt`、`ClosedBy` 及约束，只更新本题关闭留痕；重定义 `CatalogTopics`、`TopicDiscovery`、`SubmitApplication`，新增 `CloseTopic`，仅授予应用用户 `CloseTopic` 执行权。提交过程在名额判断前以 `51510` 拒绝已关闭课题；审核与退出过程未改，仍可处理已有待审和释放名额。
- 主指导详情仅在本人且未关闭时显示带当前版本的确认入口；联指、无关教师、学生与无效会话由服务端拒绝。详情和列表展示“提前停止受理”，关闭后移除关闭入口并保留名单入口；直接提交返回 409、保留个人陈述，释放名额后仍显示关闭且拒绝提交。
- 环境为 Windows、PowerShell 7.7.0、.NET SDK 10.0.401、ASP.NET Core 10.0.12。`dotnet restore Graduation.sln --locked-mode` 成功，`dotnet build Graduation.sln -c Release --no-restore` 为 0 警告、0 错误。
- 无库回归：默认入口 27 项通过，含 #42 匿名关闭 401、无效版本或未确认 400、无配置 503；`--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项、`--race-check` 1 项通过。`tests/Test-DeploymentPlan.ps1` 两组通过；实际计划确认 098 为 6 个 GO 批次，仅末批绑定 `@AppLogin`。
- 离线核对文件 SHA-256：098 `DF18A340182ACC0BFC272BD377BD44D09482AC18DE0B5A497F8B0E9A054CF27E`；[夹具](../../../tests/Graduation.Tests/Sql/CloseTopicFixture.sql) `F22E96987EF8F4D4E75326F8D6A8C14CE15F7A68C36F140FE2D2E80C643FC6CE`；`Graduation.Tests.dll` `03DB9595470863391051DD0D1CCADE47F9CB8A4584F8E962AEDE6276F3DF9AA9`。

两项验收条件均保持未勾选。本轮未连接数据库，尚未完成真实 `Graduation_Test` 的 HTTPS、SQL 权限、审核与退出联调。

### 待 db agent 验证 · 仅限独占的 Graduation_Test

由指定 db agent 在确认 `Graduation_Test` 空闲、基线已含到 092 后执行；不改 Dev/Demo 或种子，不自行输出凭据。部署使用现有 TEST 部署身份，应用验收凭据路径为当前已存在的 `C:\Users\ztrtommy\AppData\Local\Temp\graduation-auth-6755965d35a04aa493f724188b28c831\graduation-test-app.json`。

1. 将 [098](../../../database/098-t42-close-topic.sql) 按独立 `GO` 行分为 6 批，在同一事务顺序执行，仅第 6 批绑定 `@AppLogin nvarchar(128)` 为现有应用数据库用户名 `graduation_test_app`。脚本可重跑。
2. 仅在 098 提交后由部署身份单次执行 [CloseTopicFixture.sql](../../../tests/Graduation.Tests/Sql/CloseTopicFixture.sql)。脚本自带事务；唯一参数 `@FixtureHashes nvarchar(max)` 为 9 个独立随机盐 Identity 哈希组成的 JSON 数组，下标 0–8 分别对应 `fixture42-0` 至 `fixture42-8`，均使用上列受限配置中的 `Passwords["T01"]` 生成，不复制既有散列。脚本占用学年 2242，验收会关闭本题、审核两份待审并办理一次退出，成功后不要原样重复初始化或复跑。
3. 在仓库根目录执行以下精确命令，应用进程只读取上列受限配置：

```powershell
$appPath = 'C:\Users\ztrtommy\AppData\Local\Temp\graduation-auth-6755965d35a04aa493f724188b28c831\graduation-test-app.json'
dotnet restore Graduation.sln --locked-mode
dotnet build Graduation.sln -c Release --no-restore
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --close-topic-sql $appPath
```

预期退出码 0，并输出 7 条 `PASS`：无效会话拒关；主指导入口与联指无入口；确认/版本/防伪及联指、无关教师、学生拒绝且状态不变；关闭留痕、计数/历史/名额不变及详情/列表展示；关闭后直报 409 且同批次其他题仍可报名；关闭后已有待审仍可审核通过/不通过；释放名额后仍关闭且直报 409。请回报命令结果、脚本版本与独占释放情况；收到真实 TEST 通过证据后再勾选对应验收条件并更新状态。
