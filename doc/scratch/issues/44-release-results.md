# 44: 批次结束后统一公布结果

**What to build:** 为选用统一发布的批次增加公布动作，基线批次继续按审核结果即时显示。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　功能 D4 · K07 · P05 · P09 · P11  
**验证**　按下列验收条件留证  
**关联**　[用户故事 44](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望按批次统一公布录取结果，以便在选用集中发布时控制结果可见时间。

## 验收条件

- [x] 单独定义公布前学生侧报名、归属、失效原因与提示的可见内容，避免一个页面提前泄露另一个页面隐藏的结论。
- [x] 审核结束后仅获授权管理员可发布一次，公布前后审核事实、R5 禁报和 R7 名额均不改变。分别测试两种显示模式。

## 交接

没有其他工单把本票列为直接前置。

## Comments

实现分支 `codex/graduation-44` 已快进到集成基线 `6302229`。新增 `database/104-result-release.sql`；该编号避开未合并的 #38 `093`、#46 `103` 与 #49 `106`。干净建库时 `020-batch-windows.sql` 创建默认 `Immediate` 的批次字段，后续执行 040、050、080 时已有对应列。已部署数据库先执行 104，再重新部署修改后的 040、050、080 存储过程。测试夹具 `tests/Graduation.Tests/Sql/ResultReleaseFixture.sql` 依赖 104。

离线证据：在 Windows / .NET SDK 10.0.401 下执行 `dotnet restore Graduation.sln --ignore-failed-sources`、`dotnet build Graduation.sln -c Release --no-restore`，以及 `dotnet run --no-build -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj`。Release 构建与完整离线 HTTP harness 通过，涵盖默认/集中公布模式、权限和防伪、并发重复公布路由冲突、学生页面隐藏与恢复、R5 中性拒绝、撤回事实区分。离线通过不代表存储过程已在 SQL Server 执行。

待数据库负责人在隔离 `Graduation_Test` 执行 104 与夹具后运行 `dotnet run -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj -- --result-release-sql <本机秘密文件>`。该测试验证真实 SQL 授权、批次版本、审核结束边界、一次性并发公布、公布前后 `Application`/`ApprovedAt`/名额快照不变，以及学生 TopicDiscovery 统计和详情提示。当前未连接或修改数据库，此项仍未验收。

迁移 SHA-256：`1D1B0F9CF5A364749D9E99BA7DDEE0A9DF3D7D2152996DB847D4A4A4192ACEFA`。

### 2026-12-16 合并最新集成后的离线复核

已将 `codex/graduation-integration`（`81cc3c22aac2ef8d6e848af75f3b0695144584e2`，含 #36 PDF 与 #42 提前关闭）合入本分支。合并提交：`db66d2a`。保留 #44 结果隐藏/公布逻辑及 #36/#42 页面、存储过程和测试入口；`050-applications.sql`、`080-my-result.sql` 与 #44 原提交内容一致，`104-result-release.sql` 未变，哈希仍为上列值。

合并碰撞中 #44 使用 SQL 错误号 `51510` 表示结果尚未公布；#42 的提前关闭错误调整为 `51511` 并映射到 `TopicClosed`，避免覆盖结果公布错误映射。更新后的 `database/098-t42-close-topic.sql` SHA-256：`A4CBAA2FE61599FDCDE56A9A0E5512ACE12C711062440594CE04A19BEE0A2059`。

离线复核（Windows / .NET SDK `10.0.401`）：`dotnet restore Graduation.sln --ignore-failed-sources`、`dotnet build Graduation.sln -c Release --no-restore`、`dotnet run --no-build -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj` 均通过。HTTP harness 覆盖 #44 模式/公布权限、防伪、待公布中性状态与恢复结果，以及 #36 附件校验/存储/鉴权、#42 匿名拒绝和关闭请求版本/确认校验。未连接 SQL Server；结果公布、PDF、提前关闭的真实 SQL 集成验收仍待在隔离库运行，本票验收框保持未勾选。

### 2026-12-16 合入 #46/#49 后的集成与 TEST 交接

已合并集成分支 `0cb7a7a0540c32f23adc7d1025a7698119b16f73`，保留 #44 结果发布、#46 联指退出和 #49 批次统计。冲突仅涉及管理员导航和默认 HTTP harness 入口，现同时保留 `/results` 与 `/statistics` 导航及两组离线验证调用。

离线验证（Windows / .NET SDK `10.0.401`）通过：

- `dotnet restore Graduation.sln --ignore-failed-sources`
- `dotnet build Graduation.sln -c Release --no-restore`：6 个项目，0 错误、0 警告。
- `dotnet run --no-build -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj`：完整离线 HTTP harness 通过，包含 #44 结果公布页、授权、防伪、学生可见状态及 #49 统计访问与数据展示。
- `./tests/Test-DeploymentPlan.ps1`：基线、授权、扩展排序、参数绑定及 Demo 种子计划通过。
- `./Initialize-AuthDatabase.ps1 -Plan Graduation_Test`：离线生成 TEST 计划通过；没有连接或修改数据库。

HTTP harness 没有单独的 `--result-release-http` 参数；以上默认入口会调用 `ResultReleaseHttpTests.OfflineAsync()` 和 `OfflineDisplaysAsync()`。真实 SQL 入口为 `dotnet run -c Release --project tests/Graduation.Tests/Graduation.Tests.csproj -- --result-release-sql <本机秘密文件>`，只允许连接 `Graduation_Test`。

**真实 TEST 部署顺序**：空库先按 `Initialize-AuthDatabase.ps1 -Plan Graduation_Test` 输出的 31 个部署脚本依序部署（下列清单）；随后执行 `tests/Graduation.Tests/Sql/ResultReleaseFixture.sql`，为夹具生成 8 个独立密码哈希并以 `@FixtureHashes` 传入；最后运行上述 SQL HTTP 入口。若 TEST 已有基线结构，先执行 `database/104-result-release.sql`，再重新部署 `database/040-topic-discovery.sql`、`database/050-applications.sql`、`database/080-my-result.sql`，然后部署夹具。部署身份按部署计划执行脚本，应用身份使用秘密文件中的连接配置；不要把凭据写入工单。

部署计划及当前 SHA-256（按计划顺序；Windows `Get-FileHash -Algorithm SHA256`）：

```text
001-auth-schema.sql E113E251BDA60543A85E18B650BE941F1B63F460E0BCACBA7EB38E6B546344FF
002-auth-procedures.sql 55E33D951AE3A22C4530C34F5A48F793044E5D466DF42C1D7614CE9C385F684D
003-auth-seed.sql 26CAA499F46E925B9A1A3DA8E4BD45825AB6BB30A72B4C4E765BAA35C9B4BB87
Grant-AppPermissions.sql 8E7D6FECEA52775964A25BCF8FFD2F8734CB9FC7F403E1152991FB3764664525
010-role-permissions.sql B3C364D4600A80C89CBD025E28F1EE86885F33B27E9B8A2710676D8A9AC00FB6
Grant-RolePermissions.sql 1FE3E6FF9AE3F5AFE4721CC0D48DC04FADCA5404781FB283A255762529E193E6
015-user-management.sql 646C6D2E979E75972F1BACF9DF283AC7098AFE123EC791B44E91E6CDE33C3E12
020-batch-windows.sql 83102F35E6DFC52D6F36BE5332E718BF2BB8C3AAD0DD7833C5266B1A5180F3DA
025-user-roles.sql 7F10B5D389E1EC9A8DD893C20AF61F4A716195EA4BE4167E138C4293718E4532
030-topics.sql C98873A3251763696B883CEDCF468B1F07F61C6BD1466B750B1D9F2618843114
035-invitations.sql 9EAA7036B0B5121E751C6CA6E95A18CA4D87D54EC8F7E57DFAD62F4189C89139
040-topic-discovery.sql FB7A5ADB26B4B08A2921A580172A90F4C9DA4FFD19D96E4B92E8D22E0422C4C0
045-reply-invite.sql 10906D991CC19507752029D5CF0BD36D7191F8B0DAC448CF40229D2A3ED5C937
050-applications.sql BADDD693D663CFC79647F984ED894EABD452D1582D837168E843BC901DDC085A
055-withdraw-application.sql EC7FEF970E200032D57121BF722EF3ED2445D709746F183E989A0699DF2383F2
060-roster-reject.sql 9E4C7A71150A2C3835C55011781CE608EA504E8C66A01C410524DB4ACDE1AA8F
065-review-approve.sql A4EDEB6BE53A8239F799A15C6409C80F6BE8020E0CEEC58818521F2917ADD844
070-record-exit.sql 044423E8448EB064152555F3C620FF16C14A13685C3FF4088DE1121EFC51C429
075-topic-change.sql 071A74207D7634D90C1BE36A43A06DB2F1712BCF16A6A42F98B225190C506A46
080-my-result.sql C013DB8C38998F57E335B1502FDD86E543513C16E6526543A136848E1AC7E5CA
085-advisees.sql 6009FC18340642EE62989249A922B83B21C031D7DA389930EC0A16D19003EDC1
090-t35-edit-statement.sql 080257CB6E22D9B71527AEA67A4DA26A5B717CDFFB863A30BB577BB6345BBB05
091-t37-review-order.sql DB2B88E2A1DE3F1EDE6CA55F4802189D4D2BC0392EF7ECC53D4285775F34C08D
092-t40-permission-catalog.sql 1A50E5820E267BA74FDCAC38AFCD261358D7B53CFB5AB4DDFF3E6425667D2928
093-t38-favorites.sql B97D7DA5AE9014B38FD5B30772DF3306F174BC0EC1973B05366BA4B04CC465D0
096-t36-application-pdf.sql 0BB279C0C7F4B7657CAB48393BE525649C44AD873509C12B27C5427AF04A537B
098-t42-close-topic.sql A4CBAA2FE61599FDCDE56A9A0E5512ACE12C711062440594CE04A19BEE0A2059
102-exit-history.sql 5DD2AF5734D7247207763B95E06B5CEAFCEE2B23876FD6C9C8E9155E87E8DBC2
103-leave-joint.sql 2D387529C67B04FF8CCF23681C516069322EC7E6352C02D168D30C3DD79B10A1
104-result-release.sql 1D1B0F9CF5A364749D9E99BA7DDEE0A9DF3D7D2152996DB847D4A4A4192ACEFA
106-global-statistics.sql C48DBA4FDE37888F558BF9B910B7ABD97A52020F63E56D219916C1886A6F33F6
```

测试夹具 `tests/Graduation.Tests/Sql/ResultReleaseFixture.sql` SHA-256：`C6187DF8EC6E3B48BA70030860769D14B42EC8F1B3C5913346750BA149083AB7`。

夹具执行与清理：`ResultReleaseFixture.sql` 仅接受 `Graduation_Test`，事务内创建 `fixture44-admin/clerk/teacher/a/b/c/d/e` 八个账号、四个 `公布44*` 角色及教师/学生、角色授权关系；重复执行会因账号已存在而失败。`ResultReleaseHttpTests.RunSqlAsync` 没有清理入口，会创建 2600 起且避开已有学年的批次、课题及报名，并办理通过、失效、退出和拒绝等状态。测试后由数据库代理在 TEST 清理这些 `fixture44-*` 账号及其用户关系、四个 `公布44*` 角色/授权关系，以及测试产生的 2600 起学年批次和其课题、报名等依赖记录；按外键依赖顺序删除。当前未连接数据库，因此尚无真实 SQL 验收结果。

### 2026-12-16 合入 #38/#50 后的 TEST 前集成

已将 `codex/graduation-integration`（`c9372f886cefe7da2002966de80199b533d3fb85`，含 #38 收藏与 #50 名单导出）合入本分支。内容冲突仅涉及 `src/Graduation.Web/Program.cs` 与 `tests/Graduation.Tests/LoginTests.cs`：前者同时注册 `IResultReleaseStore` 和 `IFavoriteStore`，后者同时保留 `--result-release-sql` 与 `--statistics-sql` 入口。主导航自动合并后同时保留 `/results`、`/statistics` 与 `/me/favorites`。`050-applications.sql`、`080-my-result.sql`、`098-t42-close-topic.sql`、`104-result-release.sql` 及 `ResultReleaseFixture.sql` 内容与哈希未变；部署计划纳入 #38 的 `093-t38-favorites.sql`，共 31 个脚本，上列清单已补齐。

离线复核（Windows / .NET SDK `10.0.401`，未连接数据库）：

- `dotnet restore Graduation.sln --ignore-failed-sources`：6 个项目，0 错误、0 警告。
- `dotnet build Graduation.sln -c Release --no-restore`：6 个项目，0 错误、0 警告。
- 默认离线 harness：48 项 PASS，包含 #44 结果公布与待公布显示、#50 XLSX 导出与重新授权、#49 统计及既有回归。
- `--favorites-http`：6 项 PASS，覆盖 #38 收藏、分页、撤回状态、权限与会话校验。
- `--menu-http`：3 项 PASS，覆盖三类账号主导航与撤权。
- `./tests/Test-DeploymentPlan.ps1`：2 项 PASS；`./Initialize-AuthDatabase.ps1 -Plan Graduation_Test` 离线生成 31 个脚本顺序，未连接数据库。

真实 TEST 的 `ResultReleaseFixture.sql` 部署、`--result-release-sql` 验收及清理仍待数据库代理执行；本票验收框保持未勾选。

### 2026-12-16 真实 TEST 验收与合并收口

在隔离库 `Graduation_Test`（`l.kpoier.com:1344`，凭据仅通过本机秘密文件传入，未写入仓库或日志）完成真实 SQL Server 验收。按顺序部署并核对以下脚本 SHA-256：

```text
104-result-release.sql 15B6A0AFF62DF967A27212D6B69BDB87F5303EA41A939CAA948F38F5AF80A267
040-topic-discovery.sql FB7A5ADB26B4B08A2921A580172A90F4C9DA4FFD19D96E4B92E8D22E0422C4C0
050-applications.sql 0FB56C8257DAF6367E7337ADB5F310955FA4ABE90B10C3A23B7575084A35FA4E
080-my-result.sql C013DB8C38998F57E335B1502FDD86E543513C16E6526543A136848E1AC7E5CA
096-t36-application-pdf.sql 5426BA2F53BC48BD1D11AAD916E1ACB7D10ABBE4CC374CE468E452552BCCA4EB
098-t42-close-topic.sql B4F04129A65E80EB19F46CF8387350F469713C69B96DA24D197A09398C31CA3D
099-admission-correction.sql 74AF2618F7F2751582D09CF7D4EA542EB6CB6AE32D5C642EB840A5F1687CAEB8
ResultReleaseFixture.sql C6187DF8EC6E3B48BA70030860769D14B42EC8F1B3C5913346750BA149083AB7
```

部署夹具时通过受保护检查器生成 8 个独立密码哈希并传入 `@FixtureHashes`（输出 `fixture_applied_8`），随后执行：

```text
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --result-release-sql <本机秘密文件>
```

真实 TEST 共 11 项 PASS：默认即时/可选审核后公布及权限拒绝；公布前教师通过、退出、拒绝、撤题和满额待审事实；待公布时我的毕设无差异、报名中性及撤回事实保留；状态筛选不泄露；课题目录隐藏报名数/通过数/派生满额；R5 公布前禁报与中性拒绝；审核结束前拒绝公布及权限边界；并发公布仅一次且不改变审核事实、版本和名额计数；公布后恢复通过/不通过/退出/指导组/失效原因；公布后 R5/R7 事实不变；Immediate 模式即时可见且拒绝统一公布。测试使用最小权限应用账号，通过业务存储过程和查询接口断言，没有放宽基表权限。

调试过程中修复了真实部署暴露的 SQL 207（同批引用新建列）、SQL 8120（汇总查询未分组列）、#42 覆盖 #44 隐藏逻辑，以及测试直接查询基表、`fixture44-b` 行归属、审核窗口关闭后错误码和失效志愿计数断言问题。一次并发公布曾出现远程 SQL 瞬时 `503/303`，未保留内层 SQL 错误号；未修改锁超时，使用同一脚本和干净夹具复跑全部通过，如后续复现应抓取内层 `SqlException` 编号再定位。

测试后执行清理脚本并核对 `inspect`：`other_sessions=0`、`other_transactions=0`、`other_open_tran=0`，恢复基线 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`。

离线复核：`dotnet build Graduation.sln -c Release --no-restore` 为 6 个项目 0 错误、0 警告；`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认完整 HTTP harness 全部 PASS。本票两项验收已满足。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- `/results` 现支持学年筛选与完整分页导航：默认每页 20 条，可选 10/20/50，显示总数、页码、上一页/下一页和空态；筛选表单提交学年时回到第 1 页并提供重置。写成功统一返回 303，保留经校验的 `year/page/pageSize`；待公布时间显示为北京时间 `yyyy-MM-dd HH:mm` 并标明“北京时间”。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0；`ResultReleaseHttpTests.OfflineAsync` 用 25 个批次验证默认第一页 20 条、第二页链接、每页 10 条第 2 页的上一页/下一页与筛选保留、非法 `year/page/pageSize` 写请求 400，以及模式和公布成功后的 303 回写，全部 PASS。
- 未连接数据库。真实 TEST 的超过 20 个批次翻页、筛选表单、303 回写及公布行为待主会话复跑 `--result-release-sql <本机 TEST 应用秘密配置>` 并做浏览器复测。

### 2026-12-17 · 最终 TEST 复测完成

- 在 `Graduation_Test` 使用独立 `fixture44-*` 与 `2600–2699` 动态批次重新执行 `--result-release-sql`，最终修订的 11 组检查全部 PASS，覆盖待公布防泄露、并发公布仅一次、公布前后可见性、筛选和 `Immediate` 模式。
- 真实 TEST 暴露公布表单提交地址携带筛选参数，测试断言已通过提交 `6e6e1c4` 改为接受合法查询串。未放宽生产路由或权限。
- 验收后执行清理脚本，动态批次、账号及审计行均无残留，计数恢复基线。浏览器复检未在本次修订重跑，结果公布页面由离线 HTTP 测试覆盖。
