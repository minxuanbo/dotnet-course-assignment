# #29 交付运行包证据

日期：2026-12-16（北京时间），最终审查修复后的复测补充见文末。以下仅记录本票实际执行及数据库代理脱敏回传，凭据、连接串、散列和受限配置路径均不入库。

## 版本与交付物

- 洁净打包源提交：`21c376350ef5d25561bde65f4a56096d0dfd581c`。已合入集成 `189508c`（#33、#35）；后续仅更新本票证据和状态，不再改变代码或脚本。
- 运行包：`TestResults/delivery-e5e6cfa41c0540819e0ad5d72157095a/Graduation-21c376350ef5.zip`，SHA-256 `15DC547482D66B0C470B0B061716B4E88A4E5791739D572296D4E3FE915DE89B`。
- 包内 `COMMIT.txt` 为 `21c376350ef5d25561bde65f4a56096d0dfd581c`，共 440 项。含完整 `.sln`、分层源码、测试、发布站点 `web/`、`third_party/`、数据库脚本、工单及文档；含 5 个 `packages.lock.json`。不含 PDB、测试宿主 DLL、凭据示例之外的本机 JSON、PFX 或 user 文件。
- 洁净包 Release 测试宿主 `Graduation.Tests.dll` SHA-256：`1BAAAD213D00CF7C15C23306665CD2DC5B04869C6A1AAA1174A0C90B2A019E14`。
- 首次 Demo 部署使用的冻结 runner `Graduation.Tests.dll` SHA-256：`12EB7C969F75D9352F825F26B13D07A7F8021BE058ECA734A3481F90EEDC6546`。该进程从标准输入接收部署连接，仅从本机受限路径读取应用配置。

## 本地环境与验证

Windows，PowerShell 7.7.0，.NET SDK 10.0.401，ASP.NET Core 运行时 10.0.12。数据库代理核对远端 SQL Server 2022 Developer Edition 16.0.4335.5。数据库操作全部由指定数据库代理在已授权的 `Graduation_Demo` 或 `Graduation_Test` 执行，本会话未执行 DDL。

- `tools/New-Delivery.ps1` 从 `git archive` 导出提交到独立目录，确认 5 个锁文件齐全，以 `dotnet restore Graduation.sln --locked-mode` 还原并 Release 构建，0 警告、0 错误。完整输出见 [build-release.txt](build-release.txt)。
- 洁净包无参数 HTTP 套件、`--roles-http`、`--menu-http`、部署计划测试和 Demo 计划预览全部通过；日志含 29 条 PASS。默认 503 缺库路径、中文登录表单、防伪和匿名拒绝保持通过；#33 三种身份菜单、同一教师兼任及撤权回归通过。
- 离线计划按 001–003、`Grant-AppPermissions.sql`、010、`Grant-RolePermissions.sql`、015–085、数字扩展顺序列出脚本。测试扩展 `090-first.sql`、`090-next.sql`、`110-extra.sql` 按序执行，`089-ignore.sql`、`Grant-Ignore.sql`、`fixture.sql` 排除；末批含有效 `@AppLogin` 的批次记录绑定，注释中的同名文本不绑定。Demo 在扩展后加载 `900-demo-seed.sql`，TEST 不加载 900。
- 实际启动解压后的 `web/Graduation.Web.dll`，Production、空数据库配置：`/login`、`/css/site.css`、`/js/login.js` 为 200，登录页含中文标题；`/debug`、`/test/permission/account.self`、`/swagger/index.html`、`/Home/Privacy`、`/WeatherForecast` 均为 404。

## 数据库代理脱敏回传

- **Demo 首次部署。** 仅在已确认独占的空 `Graduation_Demo` 执行：ONLINE、兼容级别 160、无用户对象，开启 `ALLOW_SNAPSHOT_ISOLATION`，保持 `READ_COMMITTED_SNAPSHOT` 为 False。建立专用登录 `graduation_demo_app`，启用、默认库为 Demo、无服务器角色。部署输出“角色=3 权限=26 账号=9 教师=3 学生=5 专业=2 不同散列=9”。应用固定证书连接实测当前库和登录匹配；初始对象 EXECUTE 授权 36 项，无表 SELECT、写表授权、建表权或数据库管理角色。
- **Demo 初态。** 1 批次：学年 2026、L=3、报名开启、报名窗 t−1 天至 t+1 天、审核窗 t+1 天至 t+3 天。2 题均 Published：T03 主指导乙“实验室预约数据分析”名额 2；T02 主指导丙“图书借阅趋势分析”名额 1；两题均覆盖软件工程、计算机科学与技术。T01 未拥有题目。0 报名、0 邀请。`UX_Application_EverApproved` 与 `UX_Invitation_Live` 均唯一、筛选、启用。9 账号 Enabled=1、MustChangePassword=1、SessionVersion=1，9 个独立散列；角色账号数 1/3/5，权限点 26，角色权限关联数 11/12/6。
- **Demo 重跑。** 合入 090 扩展后再次执行部署链，预览与实测顺序均为 `090-t35-edit-statement.sql @AppLogin=2` 在 `900-demo-seed.sql` 之前。应用对象 EXECUTE 授权 36→37；9 个账号的散列和 SessionVersion 均未改变；2 题、0 报名、0 邀请保持初态。003 种子已有账号时返回，不覆盖改后密码。
- **TEST 实测。** 数据库代理回报 `--auth28-sql` 三类账号 PASS；`--statement-sql` 使用独立学年 3536 全 PASS，其中首步经真实 HTTPS 登录与 `POST /topics/{id}/applications` 提交一份陈述，返回 303 并查得一份 Pending 报名，随后针对 090 的本人修改、旧版本拒绝、越权、关窗及并发全部通过。单独重跑 `003-auth-seed.sql` 前后账号汇总散列一致，未覆盖已改密码。测试数据仅在 TEST，未写入 Demo，也未访问 Dev。

## 恢复与后续

`tools/Verify-Demo.sql` 只读核对 Demo 的隔离状态、角色权限计数、账号与资料计数、批次课题和两项唯一筛选索引。`README.md` 记录版本、账号取密与重置、初态查库、由数据库负责人保存独立 Demo 备份及在授权隔离环境还原的步骤。本票未执行实际备份文件生成、还原演练或现场首登改密，操作步骤与记录表见 人工验收手册。未新增测试数据到 Demo，也未将任何未执行项记为通过。

## 2026-12-17 最终审查修复后的真实 TEST 与离线复测

- **环境与范围。** Windows，PowerShell 7.7.0，.NET SDK 10.0.401，ASP.NET Core 运行时 10.0.12，远端 SQL Server 2022 16.0.4335.5。仅操作已授权的 `Graduation_Test`，未连接或修改 `Graduation_Demo`。部署与测试凭据来自本机受限配置，未写入仓库或输出。
- **最终部署脚本。** 通过受保护事务执行器按计划部署并核对以下文件，全部退出码 0：`database/030-topics.sql` `C98873A3251763696B883CEDCF468B1F07F61C6BD1466B750B1D9F2618843114`，`database/091-t37-review-order.sql` `C16CCEABCB8981A0BFC9491B9BAC3492FDFF682E0291D8F3FCA21BE9B34150ED`，`database/103-leave-joint.sql` `78E709F41DC788F8F16C18AC37C1E4B7B5E5F9B091CE013A5146DDC9C7D05AB8`，`database/105-remove-joint.sql` `170DAABC9E9AD92ECFBFA933014E81D9A4694DC7C2C1AD8253AC1697E1DC7544`，`database/106-global-statistics.sql` `CDB8CC139FF333720A751FD802A2238F40B359E1DCA12E48926401AD09E03255`，`database/107-transfer-lead.sql` `62B2E6E93DE12829B2ED903CAC78AA2D0CF7644A919A050FCCE2BD8CC833D675`。
- **#37 顺序窗口与批次。** `ReviewOrderFixture.sql` 以 self-managed 模式执行退出码 0，内部断言覆盖无配置参数的 `BatchRead`/`BatchSave`、历史冲突、相等边界、间隔和回滚。随后 `--batch-sql` 输出 `PASS 批次 HTTP 授权、创建编辑、筛选、北京时间、L=1 确认、版本冲突和报名开关`，临时学年 `2197` 批次已删除。
- **#41 操作日志。** 受保护夹具入口绑定 5 个独立 Identity 散列并执行 `AuditLogFixture.sql`。`--audit-log-sql` 输出 `PASS #41 TEST SQL 实际角色、课题、报名、审核、退出写入及日志对应；回滚、拒绝、返回字段和旧字段检查通过。` 随后执行 `AuditLogFixtureCleanup.sql`。
- **#44 结果公布。** `--result-release-sql` 的 11 组检查全部 PASS，覆盖待公布防泄露、并发公布仅一次、公布前后可见性、筛选和 `Immediate` 模式。`fixture44-*` 与 `2600–2699` 动态夹具清除。
- **#46 联合指导退出。** `--leave-joint-sql` 的 5 组检查全部 PASS，包含撤回课题后隐藏退出入口、SQL 直接返回 `51700`、旧页面提交返回 `403`、邀请状态与版本保持不变。学年 `2646`、随机验收专业和 `fixture46-*` 已清除。
- **#47 移除联合指导。** `--remove-joint-sql` 的 5 组检查全部 PASS，包含撤回课题后 `RemoveJoint` 返回 `51700`、HTTPS 返回 `403`、邀请关系不变。仓库版 `RemoveJointFixtureCleanup.sql` 清理学年 `2647` 与 `fixture47-*` 成功。该脚本修复为在删除账号前先清理合法业务操作产生的审计行。
- **#49、#50 统计与导出。** `--statistics-sql` 只读通过。管理员读取学年 `8535` 得到课题 1、报名 1、录取 0、参与 1178；搜索、总数、第一页、第二页和完整导出在测试数据上逐项一致，软件工程筛选导出 33 行；学年 `8535` 的 XLSX 与数据库未匹配名单逐行逐列一致，共 20 行；`S01` 导出返回 `403`，缺少或非法学年返回 `400`；`GlobalStatistics` 独立拒绝无权限学生和错误会话版本。
- **最终清理核对。** `other_sessions=0`、`other_transactions=0`、`other_open_tran=0`。无 `fixture41/44/46/47-*` 账号、角色或批次残留，恢复基线 `batches=94 accounts=1595 teachers=103 students=1494 roles=58 majors=28 topics=4618 applications=32178 invitations=287`，保留学年 `2198`、`2199` 与历史基线专业。
- **真实 TEST 暴露的测试修复。** 提交 `6e6e1c4` 修正 5 个测试或夹具文件。批次页断言接受带筛选参数的编辑链接，并确认历史重叠报名窗打开开关后显示“已截止”。联合指导退出与移除改为通过真实主指导身份调用 `ReadEditAsync` 和 `WithdrawAsync`，通过公共收件箱接口核对状态与版本，不向受限应用账号开放基表写权限。结果公布断言接受带筛选参数的提交地址。夹具清理补齐审计行删除顺序。
- **离线回归。** 清除 `ConnectionStrings__Graduation` 后，Release 构建 5 个项目 0 错误、0 警告。默认套件、`--roles-http`、`--menu-http`、`--favorites-http`、`--catalog-http`、`--correction-http`、`--exit-history-http`、`--audit-log-http`、`--remove-joint-check`、`--transfer-lead-offline database/107-transfer-lead.sql` 与 `./tests/Test-DeploymentPlan.ps1` 全部退出码 0。构建与默认套件之后又在最终提交上复跑一次。
- **未在最终修订重跑。** #03 的专用真实登录限流压测、#06 的真实用户管理筛选回写、#26 双浏览器复测、#45 最终页面真实库与浏览器检查、#48 最终 `--transfer-lead-sql` 夹具未重跑。相关此前真实记录保留在各自工单，最终修订由离线断言和本页列出的已执行复测覆盖，不将未重跑项写作最终实测通过。

## 2026-12-17 真实浏览器验收与第二轮最终交付包

- 真实 Microsoft Edge 浏览器用六个独立账号完成 43 项端到端验收，保存 17 张页面截图。覆盖批次、发布、邀请、报名、收藏、审核、联动失效、越权拒绝、退出、补录、结果、统计与导出、日志、角色、用户和窄屏布局。
- 首次访问 `/users?q=S01` 返回 500。根因是 Razor `FormTagHelper` 不允许显式 `action` 与 `asp-route-*` 同时存在。修复 `Views/Users/Index.cshtml` 的停用/启用表单为 `asp-action` 加 `asp-route-id`，并扩展 `ReviewContractTests.FilteredRedirectsAsync` 覆盖含启用、停用行的列表渲染及筛选回写。修复后默认离线套件和 43 项浏览器验收全部通过。
- 冻结提交 `4cb38e203b2a4de53b01c79110c90d1e1e4f33a2` 运行 `./tools/New-Delivery.ps1` 生成 `TestResults/delivery-32da9fbbf822493a97f540ad2f1d8e52/Graduation-4cb38e203b2a.zip`，大小 `5925427` 字节，共 548 项，SHA-256 `883BFE04416A384353A7E164680E994439B175A3B132E729F048AB73FC329973`。包内 `COMMIT.txt` 与冻结提交一致，无 PDB、PFX、user、本机配置或测试宿主。
- 洁净包锁定还原、Release 构建、默认无库测试、部署计划和 Demo 顺序预览全部退出码 0，发布成功。该冻结版本的修复已发布到验收包并通过真实浏览器完整验收。

## 2026-12-17 上一轮冻结交付包（浏览器验收修复前）

- **冻结提交与包。** 冻结提交 `490ef93a2ea492f57e7bd7ffe3c004f8fc6df2e4` 已包含实现、测试修复 `6e6e1c4`、本轮真实 TEST 直证和文档同步。运行 `pwsh -NoProfile -File ./tools/New-Delivery.ps1` 生成 `TestResults/delivery-c496d0b89d29403e9135628870a1f375/Graduation-490ef93a2ea4.zip`，大小 `5926945` 字节，共 550 项，SHA-256 `5FD5F7BF85A4FD855529203205735BD90028FC4AF392C678B20497ADD836C487`。包内 `COMMIT.txt` 与冻结提交完全一致。
- **洁净包验证。** 从 `git archive` 独立解压的源码完成 `dotnet restore Graduation.sln --locked-mode`。`dotnet build Graduation.sln -c Release --no-restore -p:DebugType=None` 构建 5 个项目，0 错误、0 警告。默认无库套件、`--roles-http`、`--menu-http`、`./tests/Test-DeploymentPlan.ps1` 和 Demo 计划预览全部退出码 0。`dotnet publish src/Graduation.Web -c Release --no-build -p:DebugType=None -o web` 成功。
- **包内容核验。** ZIP 包含 `COMMIT.txt`、`Graduation.sln`、完整源码与测试、`database/`、`tools/`、`third_party/`、文档、发布站点 `web/Graduation.Web.dll` 和 5 个锁文件。全包无 PDB、PFX、user 文件或本机秘密 JSON，`web/` 不含测试宿主。
- **发布站冒烟。** 实际启动包内 `web/Graduation.Web.dll`，使用 Production 环境与空数据库配置，在 `https://127.0.0.1:7143` 检查：`/login` 返回 200 且包含中文站点标题，`/css/site.css` 返回 200，`/debug` 与 `/swagger/index.html` 返回 404。进程检查完成后已停止。
- **提交关系。** 交付包使用冻结提交 `490ef93a2ea492f57e7bd7ffe3c004f8fc6df2e4`。包生成后的最终证据补记仅更新文档，并在提交后再次执行 Release 构建、默认离线套件和部署计划检查。
