# 30: 核对设计文档、部署说明和许可证

**What to build:** 依据最终实现核对 D4 并写出可直接复现的 README，清点 AI 参与和全部外部代码。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　基础交付 · 交付与答辩 · 第 16 周  
**需求**　交付 D3 · 交付 D4 · T5 · T6  
**验证**　X12  
**关联**　[用户故事 30](../spec.md#user-stories) · [设计 §13–§15](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为提交者，我希望让说明书、设计和实际实现相符，以便使复现、来源检查和答辩有据可查。

## 验收条件

- [x] 对照类图基数、完整状态机、权限、非功能性判据、12 条界面规范和约束位置。示范一条从联指提交到数据库回滚或提交的数据流。
- [x] 说明前置环境、连接配置、建库顺序、账号和取密办法、运行测试、演示恢复、已知限制。区分远程地址与可提交的无密配置。
- [x] 按实际模块列 AI 参与、人工修改和验证。每个外部组件登记上游地址、精确版本或提交号和许可，随源码保留原始 LICENSE、版权及 NOTICE，单列特殊许可影响。

## 对照原设计验证

- **X12**　保留建库记录、构建日志、页面截图、质量实测、许可证和现场查库记录。交付说明与最终实现一致

## 交接

直接依赖这项工作的后续工单有 [#31 在第二台电脑复现最终交付](31-clean-machine.md)。

## Comments

### 2026-12-17 · 交付文档、许可证审计与离线复核

- **范围与环境。** 在独立工作树 `C:\Users\ztrtommy\.codex\worktrees\graduation-30\dotnet-course-assignment` 的 `codex/graduation-30` 分支完成，起始与合并核对时的集成分支为 `df7412ed908b6131299df9108f60379944010a87`。环境为 Windows 10.0.26300、PowerShell 7.7.0、.NET SDK 10.0.401、ASP.NET Core 10.0.12。按工单只做离线实现与验证，未连接或修改数据库，未写入、提交或输出数据库密码、连接串或秘密配置，未 push。
- **设计核对。** [完整设计方案](../../../毕设报名管理系统_完整设计方案.md) 已更新为交付核对版 v2.0，并按最终代码与脚本修正类图基数（拆分审核与退出办理关联）、报名七态与邀请五态、`AfterReview` 未公布时的虚拟 `Unpublished` 投影（含 `Corrected` 与 `OTHER_ACCEPTED`）、33 个权限点及最后维护入口保护、约束与筛选索引位置、12 条界面规范和 N01–N08 实际状态。§8.3 按 `RosterController.Approve → SqlApplicationStore.ApproveAsync → dbo.ReviewApprove → ReviewTarget` 记录了锁内复核、通过、跨批次失效、审计、`COMMIT` 与 `CATCH ROLLBACK` 数据流及错误映射。
- **README 与总览。** [README](../../../README.md) 已按新机器复现要求重写，说明前置环境、远端 `tcp:l.kpoier.com,1344` 与可提交的无密示例、受限秘密目录、TLS 与证书校验限制、完整 19 个基线业务脚本加 2 个 Grant 脚本加 15 个扩展脚本及 Demo `900` 顺序、9 个账号取密与首登重置、离线测试、Demo 初态核对与备份恢复、已知限制、按模块的 AI 参与和人工验证。文档明确应用配置数据库连接后强制 HTTPS，当前不支持明文 HTTP 或关闭数据库证书校验。[工单总览](../../../工单总览.md) 已修正过期的“当前为规划状态”，记录 47 张 `done`、[#27](../../../.scratch/graduation/issues/27-usability-session.md)/[#31](../../../.scratch/graduation/issues/31-clean-machine.md)/[#32](../../../.scratch/graduation/issues/32-live-demo.md) 保持 `ready-for-human` 且未勾选，并保留 #25 按用户授权调整为“本机 Release Web + 远端 `Graduation_Test`”的记录。
- **许可证审计。** 按最终五个 `packages.lock.json` 核对 17 个 NuGet 包（2 个直接依赖、15 个传递依赖），其中 16 个为 MIT，`Microsoft.Data.SqlClient.SNI.runtime 8.0.0` 为微软软件许可条款而非 MIT。已在 [third_party/README.md](../../../third_party/README.md) 登记上游地址、精确版本/提交、许可证、传递依赖与特殊许可影响，并随源码保留 30 个原始许可/声明文件（17 个 LICENSE 与 13 个 NOTICE/THIRD-PARTY-NOTICES）。原始文件从本机 NuGet 缓存的 `.nupkg`/`.nuspec` 逐项核实，关键 SHA-256 包括：`Microsoft.Bcl.Cryptography/10.0.16/THIRD-PARTY-NOTICES.TXT` `30223b42688d7bd349b4dcf0008ee14b4f2364a6a7fc504ee2e4276f873c7e20`，11 个 `10.0.15` 包的 `THIRD-PARTY-NOTICES.TXT` `6d15e10a101c6bfff2ab4429ed061bf76c456fc4b23ad6b03e0d0f8377148a21`，SNI `LICENSE.txt` `9335e8bad875dd7be4eebd55d2335eb6433d1cea61aadb3817af7807bef8932a`，SqlClient `NOTICE.txt` `50f16360cd49495743b032250fb81119da8edadfb0f3c04ebd84eff6dd93b4ac`。SNI 仅允许随应用分发目标代码，不得作为独立产品分发或移除声明，分发时须保留其原始许可与 SqlClient NOTICE。
- **证据索引。** 核对 README、设计方案、工单总览、`third_party/README.md` 与本票中的相对链接，共 30、53、237、65、14 个链接，缺失 0 个。[#28 基线验收](../../../.scratch/graduation/issues/28-baseline-acceptance.md)、[#29 交付记录](../../../.scratch/graduation/evidence/29/delivery.md)、并发与故障、权限、性能、浏览器和扩展真实库证据均指向已提交文件。`.scratch/graduation/evidence/26` 保留 5 份结果 JSON 与 13 张独立夹具 PNG，完整 140 张截图只在原验收机本地 `TestResults/ui26/live`，未入库，也未编造截图、现场演示或验收结果。
- **验证命令与结果。** 在合并检查后于该工作树复跑，全部退出码 0。
  - `dotnet build Graduation.sln -c Release --no-restore -v:minimal`：5 个项目构建成功，0 个警告，0 个错误。
  - `dotnet run --project tests/Graduation.Tests -c Release --no-build`：清空进程级连接环境变量后运行，53 条 `PASS`、0 条 `FAIL`，未连接数据库。
  - `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --roles-http`：1 条 `PASS`。
  - `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --menu-http`：3 条 `PASS`。
  - `./tests/Test-DeploymentPlan.ps1`：2 条 `PASS`，覆盖基线、两次授权、扩展排序、参数绑定与 Demo/TEST 种子差异。
  - `git diff --check`（工作树）：退出码 0，无空白错误；对提交范围 `df7412e..HEAD` 运行同一检查时，仅上游逐字节保留的 LICENSE/THIRD-PARTY-NOTICES 原文触发行尾空格或文件尾空行提示，未改动原文。Markdown 相对链接检查缺失 0 个。
  - `git merge codex/graduation-integration`：集成分支 tip `df7412e` 已包含在当前分支，返回 `Already up to date.`。
- **未完成与人工事项。** #27 的 N05 五名新用户试用、#31 的 N08 第二台电脑复现、#32 的第 16 周彩排与现场演示均未执行，保持 `ready-for-human` 且验收项未勾选。Demo 备份文件生成、授权还原演练和现场首登改密未在本票执行。本票未重新连接数据库，也未重跑有状态 SQL 或浏览器验收，沿用已提交的脱敏记录并在文档中明确区分。

### 2026-12-17 · 最终审查修复的文档同步与离线复核（待主会话 TEST 复测）

- README 与完整设计方案同步记录：默认强制先报名后审核且无绕过配置；结果公布与未匹配名单的筛选、总数和 10/20/50 分页；统计导出按学年与 `q` 读取完整匹配集；界面北京时间 `yyyy-MM-dd HH:mm`、显式标签与加载状态；所有 HTTP 响应全局 `Cache-Control: no-store`。
- 修正 STD-04 表述：`tcp:l.kpoier.com,1344` 是老师/负责人授权且非秘密的测试实例地址，禁止入库的是真实登录凭据、密码、证书/私钥与生产秘密；保留 `tools/Test-RemoteSql.cs` 固定目标 `tcp:l.kpoier.com,1344` 与 `Graduation_Test` 的约束说明。
- 交付状态更正：`Graduation-21c376350ef5.zip` 明确为 #29 历史包；最终包与 SHA-256 尚未生成，须由主会话在最终冻结提交后重新运行 `./tools/New-Delivery.ps1` 并补记真实路径与哈希。
- 清除进程级数据库连接变量后，当前构建汇总为 5 个项目、0 错误、0 警告；未连接数据库。真实 TEST 的数据库迁移、HTTP/浏览器复测和最终洁净包生成仍待主会话执行；#27/#31/#32 人工状态未改。
