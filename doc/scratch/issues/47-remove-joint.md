# 47: 主指导移除指定联指

**What to build:** 主指导确认移除联指，目标教师下次请求不能再操作该题。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　F4 · R8 · R9  
**验证**　按下列验收条件留证  
**关联**　[用户故事 47](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为主指导，我希望结束指定联指在本题的权限，以便及时反映指导团队变化。

## 验收条件

- [x] 操作只作用本题一条有效联指关系，保留开始和结束历史。不能移除本人主指导身份。
- [x] 联指无权移除他人，重复移除无副作用。学生结果和教师目录同步更新，其他题不受影响。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

- 2026-12-16：新增 [105-remove-joint.sql](../../../database/105-remove-joint.sql)、主指导邀请进度的移除表单及专用 `dbo.RemoveJoint`。过程在 `Graduation.Write.v1` 锁内复核会话、`invite.send`、主指导身份和 `TopicScope`；按邀请 ID 与 RV 只结束本题 `Accepted` 关系，保留 `HandledAt` 和结束人/原因/时间，并拒绝将主指导本人作为对象。重放同一主指导已完成的移除成功返回且不再写行；其他状态或陈旧 RV 返回 51801。所有既有参与范围与指导组查询继续以 `Accepted` 判定，权限和展示立即随状态变化。Windows、SDK 10.0.401；Release 构建与离线测试通过，SQL 仅做离线部署计划和静态契约检查，未连接数据库。实际数据库部署与端到端行为仍待 TEST 验收，故本票验收框保持未勾选。

### 2026-12-16 · #47 TEST 端到端入口

- 新增 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --remove-joint-sql <本机应用秘密配置路径>`。入口先强制检查数据库名为 `Graduation_Test`，以 HTTPS 启动应用并用 `T01` 口令登录 `fixture47-0..5`；覆盖主指导移除、联指/无关教师/无权限教师/学生/本人关系拒绝、陈旧 RV/非 Accepted 拒绝、失效会话 SQL 拒绝、历史字段与幂等重放，以及学生结果、指导名单、目录和另一课题关系。
- TEST 准备顺序：部署至 `105-remove-joint.sql`；在 `tests/Graduation.Tests/Sql/RemoveJointFixture.sql` 将六个占位值替换为六个不同的 ASP.NET Identity 哈希（对应同一个本机 `T01` 密码），并只在 `Graduation_Test` 执行该夹具；把该库的连接串和 `T01` 密码放入本机秘密配置后执行上述入口。入口不打印秘密。验收失败会保留夹具，便于定位；确认后在同一库执行 `RemoveJointFixtureCleanup.sql` 清理。清理仅匹配 `fixture47-*`、保留学年及专用课题/专业/角色标记，若年份混入其他课题或标记专业/账号已被外部关系引用则停止。
- 本地验证：Release 构建、默认无参数离线测试、`--remove-joint-check` 和 `git diff --check` 通过。未读取本机秘密、未连接或改动数据库，因此 TEST 实际部署和端到端执行待负责人运行；验收框保持未勾选。

### 2026-12-16 · 合并 #49 后的 #47 离线复核

- 将 `codex/graduation-integration`（`0cb7a7a0540c32f23adc7d1025a7698119b16f73`）合并到 `codex/graduation-47`，Git 自动合并，无冲突；保留 #47 移除联指流程与 #49 统计功能。
- `dotnet build Graduation.sln -c Release`：通过，6 个项目，0 警告、0 错误。
- `dotnet run --project tests/Graduation.Tests -c Release --no-build`：默认离线测试通过，包含统计权限/展示/撤权检查。
- `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --remove-joint-check`：通过，确认 SQL 授权、TopicScope、Accepted 状态、RV、结束历史及确认表单契约。
- `./tests/Test-DeploymentPlan.ps1`：两项通过，验证扩展脚本排序及应用登录绑定。
- `database/105-remove-joint.sql` SHA-256：2C28BDAEE4632C4A37E837E727BE1C73A15547ED91C2A815DA1A438E8994FB83。未连接数据库；真实 TEST 部署和端到端验收仍未完成，验收框保持未勾选。

### 2026-12-16 · 真实 TEST 验收与合并收口

已将最新集成分支 `codex/graduation-integration`（`4b314130a3da462e3c32a86ba2f575b83c3a3885`，含 #39、#44）合入本分支，解决 `LoginTests.cs` 帮助清单冲突，合并提交 `dd289e3`。Release 构建 6 个项目 0 错误、0 警告；默认完整离线 harness、`--remove-joint-check` 和 `tests/Test-DeploymentPlan.ps1` 全部 PASS。

在隔离库 `Graduation_Test`（`l.kpoier.com:1344`，凭据仅从本机秘密配置读取）部署并核对：

```text
database/040-topic-discovery.sql A8C8906908B5AA505225C319840C8B53883C04EC38648ECFA1D69A020CA87C4A
database/080-my-result.sql 62C1A8C8159329A74EE3589B649FF123D2657FBE9877B60CA7BACC05D29A4AAC
database/098-t42-close-topic.sql 23FC937C41CA829CFF74A441AA9B9D4282DDF83D0BE47E385CB18AF1721C5E11
database/105-remove-joint.sql 2C28BDAEE4632C4A37E837E727BE1C73A15547ED91C2A815DA1A438E8994FB83
RemoveJointFixture.sql C2AD6AE817F4E8B3D6D295918821EA376AD1E8ABF4E9C85250092697BED0FC11
RemoveJointFixtureCleanup.sql 70D18E1C81BC3A19CE0DB6FBC4A5D9134A9C2A8EDCA548F4E0E524B024818B56
```

真实 TEST 调试中定位并修复两个问题：

- 夹具保留了“主指导本人作为受邀人且 Accepted”的异常邀请，用于验证不能移除本人主指导身份；`MyResult` 与 `TopicDiscovery` 的联合指导查询原先未排除当前主指导，导致主指导同时显示为联指。已在 `040`、`080`、`098` 的展示查询中统一增加 `i.InviteeId <> t.LeadId`，授权与邀请历史不变。
- `RemoveJointTests` 误把甲题的邀请 ID 用于乙题关系断言；已改为读取乙题自己的主指导邀请行，未改动产品逻辑。

执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --remove-joint-sql <本机秘密文件>`，四项真实 TEST 检查全部 PASS：

1. 联指、无关教师、学生及主指导本人移除均被拒绝。
2. HTTPS 陈旧 RV/非 Accepted 为 409；SQL 失效会话/无权限为 51700，陈旧 RV/非 Accepted 为 51801。
3. 主指导移除成功，`SentAt`/`HandledAt` 保留，`EndedAt`/`EndedBy`/`EndReason` 正确；重复移除无副作用。
4. 学生结果/指导组、教师目录/参与范围同步撤权；乙题中联指及主指导本人的关系保持 Accepted，其他题不受影响。

测试后执行 `RemoveJointFixtureCleanup.sql` 并核对 `inspect`：`other_sessions=0`、`other_transactions=0`、`other_open_tran=0`，恢复基线 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`。本票两项验收已满足。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- 根因修复：`database/105-remove-joint.sql` 的 `RemoveJoint` 在授权与最终更新都要求课题 `State = 'Published'`，撤回课题后的直接过程调用和旧页面提交均被拒且邀请保持原状态；105 与 107 的 `InvitationList` 继续保持相同已发布入口契约。
- `RemoveJointTests.RunSqlAsync` 末尾新增撤回乙题后拒绝移除并核对邀请状态/版本不变的最小回归。`--remove-joint-check` 最初发现新断言直接查询 `dbo.Invitation` 基表而失败；已改为通过公共 `SqlTopicStore.InboxAsync` 读取状态，保留原最小权限契约，不放宽断言。复跑 `--remove-joint-check` 退出码 0。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0。
- 未连接数据库，新增的撤回后断言尚未在真实 TEST 执行。待主会话重部署 `105`，按夹具流程重新准备独立数据，运行 `--remove-joint-sql <本机 TEST 应用秘密配置>` 并核对末尾新增的撤回拒绝 PASS；如继续验证移交，按 `105` → `107` 顺序部署后运行 `--transfer-lead-sql`。

### 2026-12-17 · 最终 TEST 复测完成

- 在 `Graduation_Test` 按 `105` → `107` 顺序部署最终脚本，`database/105-remove-joint.sql` SHA-256 `170DAABC9E9AD92ECFBFA933014E81D9A4694DC7C2C1AD8253AC1697E1DC7544`，`database/107-transfer-lead.sql` SHA-256 `62B2E6E93DE12829B2ED903CAC78AA2D0CF7644A919A050FCCE2BD8CC833D675`。部署后查询确认 `105` 与 `107` 的 `InvitationList` 都保留已发布课题限制，后部署 `107` 不回退 `105`。
- `--remove-joint-sql` 的 5 组检查全部 PASS，包含撤回课题后 `RemoveJoint` 直接调用返回 `51700`、HTTPS 返回 `403`、邀请状态和版本保持不变。
- `RemoveJointTests.RunSqlAsync` 改用真实主指导身份调用 `ReadEditAsync` 与 `WithdrawAsync` 撤题。夹具清理脚本补充先删除 `fixture47-*` 审计行，再清理账号，合法业务操作的外键不再阻断收尾。
- 仓库版 `RemoveJointFixtureCleanup.sql` 成功清理学年 `2647`、两条夹具课题、专用角色、专业和账号。收尾查询确认会话和事务为 0，计数恢复基线。
