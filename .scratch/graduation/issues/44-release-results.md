# 44: 批次结束后统一公布结果

**What to build:** 为选用统一发布的批次增加公布动作，基线批次继续按审核结果即时显示。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** ready-for-agent

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　功能 D4 · K07 · P05 · P09 · P11  
**验证**　按下列验收条件留证  
**关联**　[用户故事 44](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望按批次统一公布录取结果，以便在选用集中发布时控制结果可见时间。

## 验收条件

- [ ] 单独定义公布前学生侧报名、归属、失效原因与提示的可见内容，避免一个页面提前泄露另一个页面隐藏的结论。
- [ ] 审核结束后仅获授权管理员可发布一次，公布前后审核事实、R5 禁报和 R7 名额均不改变。分别测试两种显示模式。

## 交接

没有其他工单把本票列为直接前置。

## Comments

实现分支 `codex/graduation-44` 已快进到集成基线 `6302229`。新增 `database/104-result-release.sql`；该编号避开未合并的 #38 `093`、#46 `103` 与 #49 `106`。干净建库时 `020-batch-windows.sql` 创建默认 `Immediate` 的批次字段，后续执行 040、050、080 时已有对应列。已部署数据库先执行 104，再重新部署修改后的 040、050、080 存储过程。测试夹具 `tests/Graduation.Tests/Sql/ResultReleaseFixture.sql` 依赖 104。

离线证据：在 Windows / .NET SDK 10.0.401 下执行 `dotnet restore Graduation.sln --ignore-failed-sources`、`dotnet build Graduation.sln -c Release --no-restore`，以及 `dotnet run --no-build -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj`。Release 构建与完整离线 HTTP harness 通过，涵盖默认/集中公布模式、权限和防伪、并发重复公布路由冲突、学生页面隐藏与恢复、R5 中性拒绝、撤回事实区分。离线通过不代表存储过程已在 SQL Server 执行。

待数据库负责人在隔离 `Graduation_Test` 执行 104 与夹具后运行 `dotnet run -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj -- --result-release-sql <本机秘密文件>`。该测试验证真实 SQL 授权、批次版本、审核结束边界、一次性并发公布、公布前后 `Application`/`ApprovedAt`/名额快照不变，以及学生 TopicDiscovery 统计和详情提示。当前未连接或修改数据库，此项仍未验收。

迁移 SHA-256：`1D1B0F9CF5A364749D9E99BA7DDEE0A9DF3D7D2152996DB847D4A4A4192ACEFA`。
