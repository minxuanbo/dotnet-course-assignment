# 29: 从空库生成可交付的运行包

**What to build:** 冻结本次提交范围，打包可构建源码、数据库脚本、权限和演示数据。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　基础交付 · 交付与答辩 · 第 16 周  
**需求**　交付 D1 · 交付 D2 · T1 · T4 · T5  
**验证**　X12  
**关联**　[用户故事 29](../spec.md#user-stories) · [设计 §13–§15](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为提交者，我希望从洁净目录构建并初始化演示库，以便让老师能复现我提交的版本。

## 验收条件

- [x] 包含完整 .sln、分层项目、测试、依赖锁定信息和无秘密配置示例，移除无关路由、调试入口及模板模块。
- [x] 用空白演示库按序创建表、约束、筛选索引、过程、权限和种子。验证 3 角色、26 个基线权限点、1 管理员、3 教师、5 学生。重复种子不覆盖已改密码。
- [x] 预置乙、丙，甲留作现场发布。无初始报名和邀请。若选用已部署的远程演示库，先采用 #04 的核对结果并仅在获准的独立库初始化。
- [x] 从零构建、启动、登录并提交一份测试报名，记录版本和可恢复的演示初态。已纳入的扩展同时完成针对性复测。

## 对照原设计验证

- **X12**　保留建库记录、构建日志、页面截图、质量实测、许可证和现场查库记录。交付说明与最终实现一致

## 交接

第二台电脑复现与现场演示步骤见 人工验收手册。

## Comments

### 2026-12-16 · 洁净运行包、空 Demo 与真实报名验收

- **交付范围与版本。** 冻结提交 `21c376350ef5d25561bde65f4a56096d0dfd581c`（已合入集成 `189508c`，#33/#35 均在包内；之后只提交本票证据与状态）。当时使用的 `New-Delivery.ps1` 从 `git archive` 导出提交，在独立目录锁定还原、Release 构建、无库回归并发布。生成 `TestResults/delivery-e5e6cfa41c0540819e0ad5d72157095a/Graduation-21c376350ef5.zip`，SHA-256 `15DC547482D66B0C470B0B061716B4E88A4E5791739D572296D4E3FE915DE89B`。包内 `COMMIT.txt` 与源提交一致，共 440 项；含完整 `.sln`、分层源码、测试、发布站点 `web/`、第三方许可、数据库脚本和 5 个 `packages.lock.json`；无 PDB、测试宿主、PFX、user 文件或本机秘密配置。应用与部署示例模板已在最终初始化流程整理时并入 `Initialize-AuthDatabase.ps1 -Interactive`，打包脚本在最终整理时删除。
- **洁净构建、启动与清理检查。** Windows、PowerShell 7.7.0、.NET SDK 10.0.401、ASP.NET Core 10.0.12。包内 `dotnet restore Graduation.sln --locked-mode` 通过；Release 构建 0 警告、0 错误；默认无库 HTTP、`--roles-http`、`--menu-http`、[部署计划测试](../../../tests/Test-DeploymentPlan.ps1) 和 Demo 预览共 29 条 PASS。实际启动解压包的 `web/Graduation.Web.dll`（Production、空数据库配置）：`/login`、`/css/site.css`、`/js/login.js` 为 200，中文登录页可读；`/debug`、`/test/permission/account.self`、`/swagger/index.html`、`/Home/Privacy`、`/WeatherForecast` 均 404。完整输出见 [构建日志](../evidence/29/build-release.txt)。
- **部署链与种子。** [Initialize-AuthDatabase.ps1](../../../Initialize-AuthDatabase.ps1) 保留部署 JSON 标准输入（仅进程内），应用连接只从本机受限路径读取。部署器在单事务、写锁内先核对快照隔离，按 001–003、`Grant-AppPermissions.sql`、010、`Grant-RolePermissions.sql`、015–085 执行；随后按文件名排序自动执行所有 `>=090` 的数字前缀脚本，按独立 GO 行分批，只对有效 SQL 批次绑定 `@AppLogin`，排除 `Grant-*.sql`、非数字脚本及测试夹具。离线测试覆盖 `090`/`110` 扩展、注释不绑定及排除项。`900-demo-seed.sql` 仅在 Demo 最后执行并限制库名；Demo 种子不含测试报名或邀请。003 已有账号时返回，重跑不覆盖现有密码。实现见 [部署器](../../../tests/Graduation.Tests/AuthDatabaseDeployment.cs) 和 [Demo 种子](../../../database/900-demo-seed.sql)。
- **空 Demo 实际结果。** 数据库代理仅操作获准的独立库。首次部署输出“角色=3 权限=26 账号=9 教师=3 学生=5 专业=2 不同散列=9”；实际库名和专用应用登录匹配，开启快照隔离，应用初始 36 项对象 EXECUTE，无表 SELECT、写表、建表或管理角色权限。查库为 1 管理员、3 教师、5 学生；26 个基线权限点及角色关联 11/12/6；1 个 2026 学年批次（L=3、报名开启、初装起止窗符合设计）；乙由 T03 主导名额 2，丙由 T02 主导名额 1，均覆盖两个专业，甲未预置，0 报名、0 邀请；两项唯一筛选索引均启用。合入 #35 后重跑：`090-t35-edit-statement.sql` 在 `900-demo-seed.sql` 前，应用对象 EXECUTE 36→37，9 账号的散列及 SessionVersion 全部未变，2 题、0 报名、0 邀请保持初态。
- **真实首份报名与扩展复测。** 洁净包测试宿主 DLL SHA-256 `1BAAAD213D00CF7C15C23306665CD2DC5B04869C6A1AAA1174A0C90B2A019E14`。数据库代理回报 TEST 上 `--auth28-sql` 三类账号 PASS；`--statement-sql` 学年 3536 全 PASS，首步经真实 HTTPS 登录并提交一份报名，返回 303 后查得一份待审，随后 090 陈述修改及越权、旧版本、关窗、并发等针对性检查通过。TEST 重跑 003 前后账号汇总散列一致，未覆盖已改密码。测试写入仅在 TEST，Demo 未写测试数据。
- **初态恢复与未执行项。** 当时的 `Verify-Demo.sql` 只读核对 Demo 初态，README 记录版本、取密、重置、备份与授权隔离还原步骤。实际备份文件生成、还原演练及现场首登改密未在本票执行，步骤与记录表见 人工验收手册；本票未将上述未执行事项记为通过。脱敏汇总及制品指纹见 [交付证据](../evidence/29/delivery.md)。X12 所需的页面截图、性能与并发实测沿用 [#28](28-baseline-acceptance.md) 已提交证据，本票补充洁净包构建日志、制品指纹与建库/查库记录。`Verify-Demo.sql` 在最终整理时删除。

### 2026-12-17 · 上一轮最终交付包（浏览器验收修复前）

- `Graduation-21c376350ef5.zip`（SHA-256 `15DC547482D66B0C470B0B061716B4E88A4E5791739D572296D4E3FE915DE89B`）仅对应 #29 的冻结提交 `21c376350ef5d25561bde65f4a56096d0dfd581c`，不包含本轮代码审查修复，不能称为当前最终交付包。
- 最终代码审查修复、5 个测试与夹具修正（提交 `6e6e1c4`）、针对性真实 TEST 复测和文档同步均已完成，详见 [交付记录](../evidence/29/delivery.md)。#37、#41、#44、#46、#47、#49、#50 已在最终修订上复测通过，夹具清理后数据库恢复基线。
- 从冻结提交 `490ef93a2ea492f57e7bd7ffe3c004f8fc6df2e4` 运行 `./tools/New-Delivery.ps1`，生成 `TestResults/delivery-c496d0b89d29403e9135628870a1f375/Graduation-490ef93a2ea4.zip`，大小 `5926945` 字节，共 550 项，SHA-256 `5FD5F7BF85A4FD855529203205735BD90028FC4AF392C678B20497ADD836C487`。包内 `COMMIT.txt` 与冻结提交一致。
- 洁净包内 `dotnet restore --locked-mode`、5 项目 Release 构建、默认无库套件、`--roles-http`、`--menu-http`、部署计划、Demo 顺序预览和发布全部退出码 0。发布站 `web/Graduation.Web.dll` 以 Production、空数据库配置启动，`/login` 与 `/css/site.css` 返回 200，`/debug` 与 `/swagger/index.html` 返回 404，随后已停止。全包无 PDB、PFX、user 或本机秘密 JSON。
- 当前保留的 47 张开发工单全部为 `done`。此后真实浏览器验收发现并修复了用户管理页面渲染错误，最终包将从修复后的冻结提交重新生成并在后续记录补记。完整证据见 [交付记录](../evidence/29/delivery.md)。

### 2026-12-17 · 真实浏览器验收修复后的最终交付包

- 真实 Edge 浏览器验收发现 `Views/Users/Index.cshtml` 的 Razor 表单属性冲突，导致含可操作账号的用户列表返回 500。已改用 `asp-action` 和 `asp-route-id`，新增离线列表渲染断言，并完成 43 项真实浏览器验收。
- 从冻结提交 `4cb38e203b2a4de53b01c79110c90d1e1e4f33a2` 重新运行 `./tools/New-Delivery.ps1`，生成 `TestResults/delivery-32da9fbbf822493a97f540ad2f1d8e52/Graduation-4cb38e203b2a.zip`，大小 `5925427` 字节，共 548 项，SHA-256 `883BFE04416A384353A7E164680E994439B175A3B132E729F048AB73FC329973`。包内 `COMMIT.txt` 与冻结提交一致。
- 洁净包锁定还原、Release 构建、默认无库测试、部署计划、Demo 顺序预览和发布均退出码 0，无 PDB、PFX、user、本机秘密配置或测试宿主。完整证据见 [交付记录](../evidence/29/delivery.md)。
