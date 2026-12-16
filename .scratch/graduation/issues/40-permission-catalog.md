# 40: 维护权限点说明及启停状态

**What to build:** 在角色授权之外提供权限点说明及启停维护，变更后复查实际访问结果。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** 实现及离线验证完成，待独占 TEST 验收

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　A4 · T3 · P03  
**验证**　按下列验收条件留证  
**关联**　[用户故事 40](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望维护权限点清单，以便让授权页面准确说明每项能力。

## 验收条件

- [ ] 权限码不重复，说明可更新。停用点不再授予能力，不能停掉最后一个授权维护入口。
- [ ] 新增清单项不会自动开放未绑定动作。仅获授权者能维护，旧会话按更新后的集合判定。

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

### 待验证

指定 db agent 确认尚无 #40 独占 TEST 窗口，已向其交付脚本、哈希、参数与清理范围。本工作树未连接数据库或执行 DDL。两条验收均涉及真实数据库，暂不勾选。未做浏览器交互验收。

由 db agent 在获准独占后部署并复跑 092，核对过程授权和幂等性，再用上述 Release 测试入口加 `--catalog-sql <TEST 应用秘密文件>`。验证重复码及旧版本 409、说明与启停持久化、无绑定的新码、学生拒绝、两个维护入口回滚，以及同一会话批次读写撤权和恢复。各 HTTP 写入独立提交，测试在 finally 恢复批次权限。结束时核对 `batch.manage`、`role.grant`、`permission.manage` 原状态，按测试输出的精确 `extra.<guid>` 清理新增无绑定测试点。
