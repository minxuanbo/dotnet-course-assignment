# 39: 补齐批次、课题与报名的 MVC 维护操作

**What to build:** 管理员可移除从未使用且关闭的空批次，课题和报名保留可追溯的业务撤回。

**Blocked by:** [#35 开放期内修改本人的待审陈述](35-edit-statement.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S6 · P05 · P08 · P09 · K04  
**验证**　按下列验收条件留证  
**关联**　[用户故事 39](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望清理未使用的批次并核对核心对象维护操作，以便避免误删已有报名或审计历史。

## 验收条件

- [x] 逐项验证三类对象的新增、查询、修改和删除或撤回等价动作，包括待审陈述修改。
- [x] 服务端只允许删除已关闭、未使用且无课题的批次。有关联、无权限或并发新增课题时安全拒绝，历史报名和课题不能硬删除。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 冲突收敛与离线验证（待 TEST 验收）

从集成 `181b89b` 接续，解决 `IBatchStore`、`SqlBatchStore`、`Batches/Index.cshtml`、`LoginTests` 及 `BatchHttpTests` 的合并冲突，同时保留 #37 的先后时间窗逻辑、#35/#40 的集成新增功能和 #39 的批次删除逻辑。实现提交 `48b7e5f66b3f02b8cb2abce5f1111f438e22355b`；合并检查时 `codex/graduation-integration` 仍为 `181b89b`，执行 `git merge` 返回 `Already up to date.`。两项验收均待在 `Graduation_Test` 实测，未勾选。

**实现范围**

- 批次列表仅对已关闭报名的批次显示带确认的删除入口；`POST /batches/{id}/delete` 校验防伪令牌、确认值和 8 字节版本，服务端将无权限、缺失、旧版本、未关闭、已有课题或报名分别映射为 403、404、409、409、409、409。批次新增、查询、修改、打开和关闭沿用现有入口。
- [097-t39-manage-core-records.sql](../../../database/097-t39-manage-core-records.sql) 以 `CREATE OR ALTER PROCEDURE` 定义 `dbo.BatchDelete`，沿用 `Graduation.Write.v1` 事务级写锁，锁内复核启用账号、当前会话和 `batch.manage`，再校验版本、报名开关及 `Topic`/`Application` 关联。只有无关联的关闭批次会从 `dbo.Batch` 删除，过程末尾批次绑定 `@AppLogin` 并授予受限应用用户 `EXECUTE`。
- 课题和报名保持业务撤回，不提供硬删除路由；`CoreRecordsHttpTests` 覆盖批次新增查改开闭删，课题发布查改撤回，报名提交查改陈述撤回，以及关闭批次有关联、越权、旧版本、重复删除和并发发布课题等路径。

**已验证（Windows、.NET SDK 10.0.401）**

- `dotnet build Graduation.sln -c Release --no-restore`：0 个警告、0 个错误。
- `dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll`：无参数 26 项通过；追加 `--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项、`--race-check` 1 项均通过。其中无参数套件执行 #39 无库 HTTP 用例，覆盖删除入口确认、版本、权限、冲突映射及成功后回读。
- `tools/Test-DeploymentPlan.ps1` 通过；`dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll --deployment-plan database Graduation_Test` 输出末段 `097-t39-manage-core-records.sql @AppLogin=3`，确认只有末尾授权批次绑定登录参数。
- `node --check` 检查 `batches.js`、`site.js` 通过。脚本 SHA-256 为 `EF0B3E579C4816111B4AF3BA2C1ECC4A10554DBE977A9B0FF2CA57C4C174E6C1`。

**待 TEST 验收与凭据路径**

本工作树未连接数据库。请由有权限的 db agent 在独占的 `Graduation_Test` 上先核对凭据文件指向该库及脚本哈希，再部署并复跑。

- 受本机 ACL 保护的 `$deploymentSecretPath`（`deployment.json`）和 `$appPath`（`app.json`）由 [New-AuthSecretDirectory.ps1](../../../tools/New-AuthSecretDirectory.ps1) 生成；均为本机临时目录下的绝对路径，秘密不进入仓库或工单。`$appPath` 须包含已启用且已完成首次改密的 `admin`、`T01`、`S01` 测试口令。
- 部署命令：`./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath $deploymentSecretPath -AppSecretPath $appPath`。部署后确认重复执行该脚本成功、末段已授予 `dbo.BatchDelete` 的 `EXECUTE`、无效会话返回 SQL 51200、无权限账号返回 SQL 51200。
- 验收命令：`dotnet run --project tests/Graduation.Tests -c Release --no-build -- --manage-sql $appPath`。需确认开放批次拒绝删除、旧版本和不存在的批次被拒、关闭但存在课题或历史报名时拒绝且记录保留、关闭空批次删除成功且重放返回 404，以及多轮“删除批次 / 新增课题”并发测试恰有一方成功。
- 待上述真实数据库结果与脚本重复部署结果回传后，再勾选本票两项验收并更新状态。

### 2026-12-16 真实 TEST 验收与合并收口

已将最新集成分支 `codex/graduation-integration`（`0cf2bc0447909b9c3592fe0338631750910e8f0d`，含 #44 结果公布）合入本分支，解决 `LoginTests.cs` 参数帮助清单冲突（同时保留 `--manage-sql` 与 `--correction-sql`），合并提交 `823ea04`。离线 Release 构建 6 个项目 0 错误、0 警告；默认完整 HTTP harness 全部 PASS；`tests/Test-DeploymentPlan.ps1` 两项 PASS。

在隔离库 `Graduation_Test`（`l.kpoier.com:1344`，凭据仅通过本机秘密文件传入）按顺序重新部署并核对：

```text
database/030-topics.sql DFCE061A55B94F0EB7D0B47802E8FDC7C741538A3C28A5C55E0C99467177B289
database/097-t39-manage-core-records.sql EF0B3E579C4816111B4AF3BA2C1ECC4A10554DBE977A9B0FF2CA57C4C174E6C1
```

随后执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --manage-sql <本机秘密文件>`，八项真实 TEST 检查全部 PASS：

1. `097 BatchDelete` 拒绝无效会话与无权限账号。
2. 学年 2699 批次新增、查询和修改。
3. 学年 2699 批次开关、未关闭拒绝、旧版本与越权拒绝。
4. 学年 2699 课题发布、查询和修改。
5. 学年 2699 报名提交、查询、待审陈述修改和撤回，历史保留且无硬删除入口。
6. 学年 2699 关闭后有关联拒绝、课题业务撤回保留历史、批次不删除。
7. 学年 2698 关闭空批次删除、查询消失及重放 404。
8. 并发删除批次与新增课题恰一方成功，另一方安全拒绝且无孤儿课题。

测试后执行 `cleanup39.sql` 并核对 `inspect`：`other_sessions=0`、`other_transactions=0`、`other_open_tran=0`，恢复基线 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`。本票两项验收已满足。
