# 40: 维护权限点说明及启停状态

**What to build:** 在角色授权之外提供权限点说明及启停维护，变更后复查实际访问结果。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　A4 · T3 · P03  
**验证**　按下列验收条件留证  
**关联**　[用户故事 40](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望维护权限点清单，以便让授权页面准确说明每项能力。

## 验收条件

- [x] 权限码不重复，说明可更新。停用点不再授予能力，不能停掉最后一个授权维护入口。
- [x] 新增清单项不会自动开放未绑定动作。仅获授权者能维护，旧会话按更新后的集合判定。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 开发与离线验证

从 #28 已完成的 `d75b37c` 开始，功能提交 `9d04eb5`，在 #40 分支合入集成 `1cde232` 后复用 #33 认证夹具至 `79a1ea2`。随后以 `f0d5a8b` 合入含 #35 的集成 `189508c`，重新构建并复跑下列全部离线检查。

- [目录入口](../../../src/Graduation.Web/Controllers/PermissionsController.cs) 位于 `/permissions`，按 `permission.manage` 控制菜单、读写请求及存储过程。支持按码或说明搜索、分页、新增和编辑。权限码创建后不改名，新增不绑定角色，不注册动作。停用保留角色绑定，角色配置页标记已停用，重新启用恢复原授权。
- [增量脚本 092](../../../database/092-t40-permission-catalog.sql) 在基线及种子之后按 GO 分批执行，最后一批绑定 `@AppLogin`。首次为持有 `role.grant` 的管理员种子角色配置目录权限，重跑不重置说明和已撤授权。沿用权限码主键并增加 Enabled 和 RV。写入持有 `Graduation.Write.v1` 后复核权限，按版本更新。停用后调用 `RoleEnsureGrantAccess` 并核对目录维护权限。旧 Cookie 由 `AuthReadSession` 经 `EffectivePermission` 重新计算有效集合。
- Windows、.NET SDK 10.0.401、Kestrel HTTPS。执行 `dotnet.exe restore Graduation.sln --source third_party -p:NuGetAudit=false` 离线还原成功，`dotnet.exe build Graduation.sln -c Release --no-restore` 为 0 警告、0 错误，`node.exe --check src/Graduation.Web/wwwroot/js/permissions.js` 通过。
- 运行 `dotnet.exe tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll`，无参数 22 项、`--catalog-http` 2 项、`--menu-http` 3 项、`--roles-http` 1 项、`--race-check` 1 项通过。最后一项仅复核既有竞争证据。
- [目录 HTTP 测试](../../../tests/Graduation.Tests/PermissionCatalogTests.cs) 首轮新增页 404、非法新增 404、列表 GET 405，逐项实现后通过。账号和目录使用内存夹具，实际经过登录、防伪校验、Cookie、MVC 授权和 Razor。验证匿名跳转、非法码与缺版本 400、缺防伪令牌 400、存储不可用 503、筛选及编辑后 303 与回显。已登录管理员移除维护码后，即使持有角色授权和相似权限码，菜单仍隐藏，目录读写和旧表单均返回 403。

### 2026-12-16 · 真实 TEST 数据库验收（由 db agent 执行）

以下结果由指定 db agent 在隔离 `Graduation_Test` 库执行并回报，本工作树未自行连接数据库或执行 DDL。验收时核对的提交、脚本、测试源码和 Release DLL 哈希均与上节一致。

- 部署前 TEST 空闲（其他会话/事务为 0）。`Permission` 尚无 `Enabled`/`RV`，`PermissionList`/`PermissionSave` 不存在，共 26 个权限点且 `extra.*` 为 0。
- 092 经固定证书连接和隐藏 SA 输入按 `self-managed` 6 批部署，末批绑定 `@AppLogin=graduation_test_app`。同一参数再次部署成功；权限点总数 26→27，复跑未重置说明、角色绑定或 RV。受限应用仍仅持有对象级 `EXECUTE`，授权数 37→39，新增 `dbo.PermissionList` 和 `dbo.PermissionSave`，无表 DML 授权。`permission.manage` 为启用、说明“维护权限点”、仅绑定管理员角色；`role.grant` 与 `batch.manage` 原绑定保留。
- db agent 使用上述 Release 测试入口执行 `--catalog-sql <TEST 应用秘密文件>`，退出码 0，耗时 9583 ms。两项实测输出均 PASS：
  - `PASS #40 新增、重复码拒绝、修改后重新查询和旧版本冲突`。
  - `PASS #40 保护两处维护入口、旧会话批次读写撤权和重新启用`。
- 测试新增 `extra.564e73e440c24663b551b0c10442247c`，核对说明更新为“更新后的说明”、状态停用且无角色绑定。db agent 仅删除该精确权限点行；终态共 27 个权限点、`extra.*` 为 0。`batch.manage` 恢复为启用、说明“维护批次”、绑定 3 个角色，`role.grant` 与 `permission.manage` 保持启用并仅绑定管理员。终态其他会话/事务及本会话事务均为 0，TEST 已释放空闲。未触碰其他库或 Dev/Demo。

两条验收均有真实数据库实测支持，已勾选。证据范围为离线认证 HTTP 回归与真实 TEST 数据库验收，未单独进行人工浏览器交互验收。
