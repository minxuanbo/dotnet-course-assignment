# 47: 主指导移除指定联指

**What to build:** 主指导确认移除联指，目标教师下次请求不能再操作该题。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** ready-for-agent

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　F4 · R8 · R9  
**验证**　按下列验收条件留证  
**关联**　[用户故事 47](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为主指导，我希望结束指定联指在本题的权限，以便及时反映指导团队变化。

## 验收条件

- [ ] 操作只作用本题一条有效联指关系，保留开始和结束历史。不能移除本人主指导身份。
- [ ] 联指无权移除他人，重复移除无副作用。学生结果和教师目录同步更新，其他题不受影响。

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
