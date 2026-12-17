# 49: 管理员查看批次统计和未匹配名单

**What to build:** 管理员选择学年后查看四项统计和可核对的计算口径。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　G3 · K03  
**验证**　按下列验收条件留证  
**关联**　[用户故事 49](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望统计课题、报名、录取率和未匹配学生，以便核对本批次双选进展。

## 验收条件

- [x] 先记录批次参与学生名单的来源与范围。建议录取率取范围内当前已录取人数除以参与人数。未匹配名单取参与集合减当前已录取集合，分母为零显示“—”。
- [x] 课题数、累计报名份数与录取人数分别计量，不因多专业和多联指重复。退出后重新核对，非管理员默认不可见。

## 交接

直接依赖这项工作的后续工单有 [#50 导出已授权的学生名单](50-export-roster.md)。

## Comments

### 2026-12-16 · 离线实现与待 DB 验收

- **参与学生口径（固定，各学年共用）**　系统没有批次选课名单，因此参与学生定义为同时满足以下条件的账号集合：`Account.Enabled = 1`、存在 `dbo.Student` 资料、通过启用角色和启用权限点的 `dbo.EffectivePermission` 获得 `application.mine`。不额外要求 `MustChangePassword = 0`。未匹配名单为该集合减去当前已录取学生集合。
- **统计口径**　课题数为所选 `Batch` 下的 `Topic.Id` 数量；累计报名份数为该批次全部 `Application` 记录数，包含 `Pending`、`Approved`、`Rejected`、`Withdrawn`、`Invalidated`、`Exited`；当前录取人数为该批次 `Application.State = Approved` 的 `StudentId` 去重人数，`Exited` 不计当前录取但计入累计报名；录取率为当前录取人数除以参与学生人数，分母为 0 时页面显示“—”。查询不关联 `TopicMajor` 或 `Invitation`，多专业、多联指和多重角色不会造成重复计数。
- **实现位置**　[106 增量脚本](../../../database/106-global-statistics.sql) 幂等新增 `statistics.read`（说明“查看全局统计”），首次仅授予内置管理员角色；`dbo.GlobalStatistics` 在同一 `SNAPSHOT` 事务中独立复核会话与权限、列学年、汇总四项指标并返回未匹配名单，末批绑定 `@AppLogin` 授予对象级 `EXECUTE`。应用层为 [统计契约](../../../src/Graduation.Application/Statistics/IStatisticsStore.cs)、[SQL Store](../../../src/Graduation.Infrastructure/Statistics/SqlStatisticsStore.cs)、[控制器](../../../src/Graduation.Web/Controllers/StatisticsController.cs) 和 [Razor 页面](../../../src/Graduation.Web/Views/Statistics/Index.cshtml)，导航入口按 `statistics.read` 动态显示；匿名、未授权、撤权、非法学年、无批次、数据库拒绝和不可用分别处理。
- **离线验证环境**　Windows `10.0.26300`、PowerShell `7.7.0`、.NET SDK `10.0.401`。执行 `dotnet restore Graduation.sln --source third_party -p:NuGetAudit=false` 离线还原成功；`dotnet build Graduation.sln -c Release --no-restore` 为 0 警告、0 错误。
- **离线测试结果**　`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认 30 项通过，其中新增 5 项统计检查覆盖匿名跳转、非管理员不可见且直访 403、学年选择与四项指标渲染、零分母“—”及未匹配名单、非法参数/403/404/503、同一 Cookie 撤权；`-- --menu-http` 3 项、`-- --catalog-http` 2 项、`-- --roles-http` 1 项通过；`./tests/Test-DeploymentPlan.ps1` 2 项通过，已断言 106 排在 092 之后、四段 GO 的最后一段绑定 `@AppLogin`。`git diff --check` 通过。
- **哈希**　`database/106-global-statistics.sql`：`4B4F3ABDFB5C8215E61BDA52B2EF3CB436268175F93E2E937347D64E73DCC23C`；`Graduation.Web.dll`：`073D7C57468111B2C67C8D931157FA0007A404786E7340933230CA54F8F21F7F`；`Graduation.Tests.dll`：`C076E48D76CDAF2AD88EDBCBD9C1B93BA8802EEEB9292A548D5273F966CA8ED4`。
- **真实 TEST 验收（2026-12-16）**　数据库负责人通过受保护事务执行器在隔离 TEST 独立部署 `database/106-global-statistics.sql` 两次；每次均为 4 个 GO 批次，均退出码 0 且重跑幂等。脚本 SHA-256：`4B4F3ABDFB5C8215E61BDA52B2EF3CB436268175F93E2E937347D64E73DCC23C`。`--statistics-sql` 退出码 0，2 组 PASS：管理员菜单/读取与学生拒绝；并验证 `GlobalStatistics` 拒绝无权学生及错误会话版本。
- **TEST 统计夹具结果**　年份 4949 包含 2 个课题、每题 2 个专业、每题 2 个已接受联指、六种状态各 1 份报名（Pending、Approved、Rejected、Withdrawn、Invalidated、Exited）；参与账号包含重复角色账号，并排除禁用、缺学生资料和缺权限账号。结果为 topics=2、applications=6、participants=1184（基线 1178 + 6 个唯一纳入账号）、admitted=1（仅 Approved，Exited 不计）、unmatched=1183。未匹配包含 fixture49-1/4/5/6，排除已录取 fixture49-2 及所有排除账号。清理后恢复基线：batches=94、accounts=1595、teachers=103、students=1494、roles=58、majors=28、topics=4618、applications=32178；无残留 session 或 transaction。零分母页面显示“—”由离线页面/store 测试覆盖，SQL 公式在参与人数为零时返回 NULL。
- **本次合并验证**　将 `codex/graduation-integration`（`4ecf436634b5fb82d4b9f3c84e0d79da99834a24`）合并到 `codex/graduation-49`，保留后续集成变更并恢复 #49 统计功能。`dotnet build Graduation.sln -c Release` 通过，0 警告、0 错误；`dotnet run --project tests/Graduation.Tests -c Release --no-build` 无参数离线测试通过，统计匿名访问、非管理员拒绝、渲染/零分母、错误处理及撤权检查均 PASS。此工作树未连接数据库；TEST 数据来自受保护执行器的独立实测记录。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- `database/106-global-statistics.sql` 的 `GlobalStatistics` 新增 `@Query`、`@Offset`、`@PageSize` 与 `UnmatchedTotal`，未匹配名单支持按学号、姓名、专业搜索，按固定顺序分页；四项汇总始终按完整批次计算，不随搜索变化。控制器校验 `q`、`page` 与 10/20/50，视图提供总数、页码、前后页、重置和搜索/全局空态。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0；`StatisticsHttpTests.OfflineAsync` 新增搜索学号/姓名/专业、第一页/第二页、每页 10/50、空态、总数和汇总不受搜索影响的断言，全部 PASS。
- 同时扩充 `--statistics-sql` 的 TEST 断言，在真实返回的未匹配名单非空时按首个专业搜索，核对完整匹配总数、第一页/第二页和带 `q` 的导出。未连接数据库；待主会话重部署 `106` 后运行 `--statistics-sql <本机 TEST 应用秘密配置>` 复测。

### 2026-12-17 · 最终 TEST 复测完成

- 在 `Graduation_Test` 部署最终 `database/106-global-statistics.sql`，SHA-256 `CDB8CC139FF333720A751FD802A2238F40B359E1DCA12E48926401AD09E03255`。
- `--statistics-sql` 全部 PASS。管理员读取学年 `8535` 得到课题 1、报名 1、录取 0、参与 1178。真实返回名单上的搜索总数、第一页、第二页和完整筛选导出一致，软件工程筛选导出 33 行，汇总不随搜索变化。
- 同一入口独立确认 `GlobalStatistics` 拒绝无权限学生和错误会话版本。此次验收为只读，没有夹具写入或残留。默认离线套件中的统计页面回归与 Release 构建通过。
