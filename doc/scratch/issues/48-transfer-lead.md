# 48: 在事务内移交唯一主指导

**What to build:** 现任主指导向一名有效联指移交，本题在任意可见时刻始终只有一名主指导。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　F4 · R8 · R9  
**验证**　按下列验收条件留证  
**关联**　[用户故事 48](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为主指导，我希望把主指导交给已接受邀请的同事，以便确保交接过程中始终有人负责。

## 验收条件

- [x] 由现任主指导选定有效联指并确认，事务内结束接任者原联指关系并替换主指导，记录前后人员与时间。
- [x] 旧主指导失去专属权，默认不自动转为联指。名额、原录取和历史办理人不变。
- [x] 并发移交、目标资格变化或中途失败时，不能出现零名或两名主指导，旧页面写入重验权限。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

- 2026-12-16：已实现事务内移交。`database/107-transfer-lead.sql` 新增持久化前后主指导及 UTC 时间记录、移交过程，并为联指邀请列表返回邀请与课题 rowversion。过程沿用 `Graduation.Write.v1`，复核现任主指导会话/权限、目标教师启用状态/响应权限/当前 Accepted 邀请及 TopicScope；同一事务结束原邀请、替换 `Topic.LeadId` 并写历史。失败回滚；旧主指导不自动建联指。邀请页要求明确勾选确认，旧页面操作由原数据库过程按当前 LeadId/TopicScope 重新鉴权。
- 离线证据：`dotnet build Graduation.sln -c Release` 通过（6 项目，0 错误、0 警告）；`dotnet run --project tests/Graduation.Tests -c Release` 通过全部无数据库 HTTP/离线验收；`dotnet run --project tests/Graduation.Tests -c Release -- --transfer-lead-offline database/107-transfer-lead.sql` 通过锁、资格/版本复核、事务顺序及历史契约检查；`dotnet test Graduation.sln -c Release --no-build` 成功（解决方案未发现 xUnit/NUnit 测试项）。未部署脚本、未连接数据库；SQL Server 实际部署及并发运行验收待数据库环境。

- 2026-12-16 合并验证：已将最新 `codex/graduation-integration`（`0cb7a7a0540c32f23adc7d1025a7698119b16f73`，含 #49 统计）合入本票，保留 #48 移交实现及 #49 统计实现；无冲突。`dotnet build Graduation.sln -c Release` 通过（6 项目，0 错误、0 警告）；`dotnet run --project tests/Graduation.Tests -c Release --no-build` 完整离线 HTTP 验收通过，包含 #49 管理员/权限与统计页面检查；`dotnet run --project tests/Graduation.Tests -c Release --no-build -- --transfer-lead-offline database/107-transfer-lead.sql` 通过 #48 锁、身份/资格/版本复核、原子更新及持久化历史契约；`git diff --check` 通过。`database/107-transfer-lead.sql` SHA-256：`DD2A98A1D32081BC8156695C88C6CED30B0D082F19E178DE2E6620FAF164D9FF`。本次仅离线验证，未连接或修改 TEST 数据库；SQL 实际部署及并发数据库验收仍待后续授权环境。

- 2026-12-17 冲突处理与 TEST 入口准备：合并提交 `13072b9` 已合入集成提交 `3e7784b`，保留 #48 移交与 #47 移除联指两套动作、共享版本校验、视图确认表单及 `ITopicStore` 假实现。修复 `database/107-transfer-lead.sql`：移交结束邀请时不再覆盖 `HandledAt`，选择接任者排除现任主指导，新增仅当前主指导可读的 `dbo.TopicLeadTransfers`；统一 `database/105-remove-joint.sql` 与 `107` 的 `InvitationTopic`（`Title, State, RV`）及 `InvitationList`（首结果集 `Title, Total, TopicVersion`，行结果集 `Id, DisplayName, EmployeeNo, State, SentAt, RV, CanRemove`）契约，按 105 → 107 部署不回退 #47。新增 `--transfer-lead-sql` 入口、`TransferLeadTests.cs`、9 个独立哈希占位的 `TransferLeadFixture.sql` 及严格校验 `Graduation_Test`/2648/`fixture48-*` 的清理脚本。离线证据：`dotnet build Graduation.sln -c Release` 通过（6 项目，0 错误、0 警告）；默认无参数套件、`--transfer-lead-offline database/107-transfer-lead.sql`、`--remove-joint-check` 均通过；`git diff --check` 通过。真实 TEST 尚未执行，未连接或修改任何数据库；验收条件保持未勾选。TEST 顺序：部署 `database/105-remove-joint.sql` → `database/107-transfer-lead.sql` → 将夹具 9 个 `REPLACE-HASH-*` 替换为 T01 口令的 9 个独立 Identity 哈希并在 `Graduation_Test` 执行 `TransferLeadFixture.sql` → 运行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --transfer-lead-sql <本机应用秘密文件路径>` → 执行 `TransferLeadFixtureCleanup.sql`。

- 2026-12-17 真实 TEST 验收完成：在 `Graduation_Test` 按顺序部署 `105-remove-joint.sql` 与 `107-transfer-lead.sql`（6 批，末批绑定受限应用用户），通过 `inspect fixture 9 <应用秘密文件> tests/Graduation.Tests/Sql/TransferLeadFixture.sql` 绑定 9 个独立 Identity 哈希生成 `fixture48-0..8` 隔离夹具。修复测试中对相对 `Location` 头误用 `AbsolutePath` 的问题，并改为参数绑定夹具哈希。执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --transfer-lead-sql <本机应用秘密文件路径>` 通过，覆盖：页面仅对有效联指显示移交/移除、主指导本人及等待中无表单、无权限与非主指导被拒；非法输入 400、陈旧双 RV 回滚 51803、停用/无响应权/自邀 409、写锁失败 51001；甲题移交成功并保留 `SentAt`/原 `HandledAt`、写入 `EndedAt`/`EndedBy`/`EndReason='移交主指导'` 与 UTC 移交历史，旧主指导失去专属权且不自动成为联指，名额/录取/办理人字段不变，学生指导组更新；乙题不受影响；乙题双接任者并发移交恰一方成功，始终唯一主指导，旧页面与旧表单重验拒绝。验收后执行 `TransferLeadFixtureCleanup.sql`，`inspect` 核对 `other_sessions=0 other_transactions=0 other_open_tran=0`，计数恢复为 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`；只读查询确认 `fixture48-*`、2648 批次、`LeadTransferHistory`、`AuditLog` 及专用角色/专业均无残留。

### 2026-12-17 · 最终审查修复离线回归（107 已部署，最终移交夹具未重跑）

- 邀请发送、移除与移交控制器统一改用共享 `RowVersion.ParseHex`，保持 16 位十六进制到 8 字节的原有语义；`TransferLeadOfflineTests` 新增核对共享解析器和 `database/107-transfer-lead.sql` 的 `@LockTimeout = 3000` 契约。105 的撤回拒绝和 107 的 `InvitationList` 一致契约同时由 `ReviewContractTests` 检查。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0，`--transfer-lead-offline database/107-transfer-lead.sql` 退出码 0，`--remove-joint-check` 退出码 0。
- 未连接数据库。待主会话按 `105` → `107` 顺序重部署并经独立夹具运行 `--transfer-lead-sql <本机 TEST 应用秘密配置>`，确认移交与撤回拒绝没有互相回退。

### 2026-12-17 · 最终交付状态

- 最终 `database/105-remove-joint.sql` 与 `database/107-transfer-lead.sql` 已按顺序部署到 `Graduation_Test`。`107` SHA-256 `62B2E6E93DE12829B2ED903CAC78AA2D0CF7644A919A050FCCE2BD8CC833D675`，部署后确认 `InvitationList` 保留 `105` 的撤回校验契约。
- 最终修订的 `--transfer-lead-offline database/107-transfer-lead.sql`、`--remove-joint-check`、默认离线套件、Release 构建和部署计划检查全部通过。`--remove-joint-sql` 的真实 TEST 复测另见 #47。
- 最终修订没有重新运行 `--transfer-lead-sql` 独立移交夹具。本票此前真实 TEST 移交、并发与清理记录保留为原提交的验收证据，最终共享 RowVersion 与锁超时改动由离线契约验证覆盖。
