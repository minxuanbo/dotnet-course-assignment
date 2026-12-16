# #29 交付运行包证据

日期：2026-12-16（北京时间）。以下仅记录本票实际执行及数据库代理脱敏回传；凭据、连接串、散列和受限配置路径均不入库。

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

`tools/Verify-Demo.sql` 只读核对 Demo 的隔离状态、角色权限计数、账号与资料计数、批次课题和两项唯一筛选索引。`README.md` 记录版本、账号取密与重置、初态查库、由数据库负责人保存独立 Demo 备份及在授权隔离环境还原的步骤。本票未执行实际备份文件生成、还原演练或现场首登改密；这些属于数据库负责人及 [#31](../../issues/31-clean-machine.md)、[#32](../../issues/32-live-demo.md) 的换机/彩排范围。未新增测试数据到 Demo，也未将任何未执行项记为通过。
