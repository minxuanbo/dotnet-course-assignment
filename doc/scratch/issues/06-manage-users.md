# 06: 管理用户、停用账号和重置密码

**What to build:** 管理员能新建带身份资料的账号，搜索并停用、恢复或重置目标账号。

**Blocked by:** [#05 完成首次改密和本人改密](05-change-password.md)

**Status:** done

**范围**　基础交付 · 用户与批次 · 第 13 周  
**需求**　A2 · T2 · T3 · P02  
**验证**　V02 · N04 · U06 · U09 · U10 · U11  
**关联**　[用户故事 06](../spec.md#user-stories) · [设计 §5、§6、§8](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望按身份查找、创建和维护账号，以便让入学、停用和密码恢复都可办理。

## 验收条件

- [x] 按登录名、姓名、状态检索，分页并处理空态。新建时区分学号及专业、工号。重复登录名、学号或工号被拒。
- [x] 停用须确认，旧会话立即失效，身份资料和历史保留。恢复后管理员可下发一次性临时密码，并要求首次改密。
- [x] 禁用最后一个可维护授权的账号被拒。其他用户直接调用管理动作返回拒绝，未授权请求不改变账号。

## 对照原设计验证

- **V02**　检索、分页、新建测试账号，校验重复账号或学号被拒。停用后无法使用，恢复并重置后临时密码须改密

## 交接

直接依赖这项工作的后续工单有 [#09 给用户授权并验证即时撤权](09-assign-roles.md)。

## Comments

### 2026-12-16 · 015 已就绪，请主会话协调部署

- 专用工作树 `graduation-06/dotnet-course-assignment`，仅在 `Graduation_Test` 验收。已具备 001–003、Grant-AppPermissions、010（含 RoleRequireAccess / RoleEnsureGrantAccess）且 ALLOW_SNAPSHOT_ISOLATION ON 时，直接运行 `database/015-user-management.sql`。不重跑种子，不需要先部署 020 或 030。
- 请部署方在同一个事务中按独立行 GO 切分，顺序运行 5 批。前 4 批无参数，末批仅绑定 `@AppLogin sysname`（NVarChar 128，既有 TEST 应用数据库用户名），授予 UserList、UserCreateOptions、UserCreate、UserChange 的 EXECUTE。无基表授权、无数据初始化。UserList 以所有者上下文探测可选的 #10 Topic 表，仅向有停用权限的管理人员返回所涉已发布主指导课题标题。
- 本票不自行执行 DDL。受限应用账号已通过 HTTPS 登录，首个检索测试在实现前实测 404。主会话部署后的联调结果见下文。

### 2026-12-16 · 实现与联调

- Windows，.NET SDK 10.0.401。专用分支 `codex/graduation-06` 从 `d2d7c9d` 开始，功能提交 `3ef1bbc`，`53979c5` 合入集成 `e28833a`。工作区保留角色管理、用户管理和发布课题入口。
- 主会话确认 015 原子部署。本票未执行 DDL，受限应用身份复核四个过程均可执行。管理请求分别校验 user.read/create/enable/disable/reset。仅有 user.grant 时可同时选择具备 account.self 的初始角色，不从学号或工号推断权限。暂不授权时先建立身份，须经 #09 分配可改密角色才能完成首次登录。
- `dotnet build Graduation.sln -c Release` 0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过 8 项，追加 `-- --roles-http` 通过角色匿名回归，追加 `-- --users-sql <本机受限配置路径>` 通过 HTTPS + Graduation_Test 验收。分页用例要求库内至少 11 个账号，现有隔离库满足。测试账号使用随机 T06- 前缀，本轮完成和早期失败遗留的账号均已停用，保留资料。种子只用于登录及检索，未更改。
- V02、U06、U10 检索从 404 到 200。覆盖登录名、姓名、状态、字面通配符、每页 10 条进入第二页、筛选空态和清空入口。新建同时带学号、专业、工号的独立账号，回读身份。登录名大小写重复、学号重复、工号重复均为 409，缺专业为 400，保留输入且无失败残留。
- N04、U11 停用与重置未确认均为 400。停用后原会话跳转登录，原密码登录 401，身份保留，恢复后能登录。旧版本重置 409。重置撤销已登录会话，旧口令失效，临时密码响应 no-store，首次登录强制改密，改密后临时密码失效。采集的服务日志、应用配置未发现本轮口令。另只读核对 #10 主指导停用确认内容含所涉已发布课题。停用过程只更新 Account，未对有报名历史的真实账号做写入测试。
- U09、U11 `node.exe --check src/Graduation.Web/wwwroot/js/users.js` 通过。Edge 无头合成表单加载实际脚本，显式触发失焦事件、输入修正、联动校验和首错聚焦、取消与确认后禁用按钮以及确认字段均通过。完整登录与提交走 HTTPS 测试，双浏览器整页检查留给 #26。
- 第三项中，学生携带有效令牌直接访问管理页面、创建、停用、启用和重置均为 403，普通独立账号直接调用停用过程同样被拒，目标原版本仍可提交。缺令牌创建为 400。停用在锁内更新后、提交前调用 `RoleEnsureGrantAccess`，51074 回滚并映射为 409。#07 已记录角色路径的 51074 实测。初次联调时种子管理员仍有授权能力，停用独立 T06 账号无法触发最后入口条件，后续由部署者单独补验。

### 2026-12-16 · 第三项补验通过，工单关闭

- 主会话已允许仅在 `Graduation_Test` 对唯一 admin 做停用回滚验证。010、015 已部署后，由部署者用独立连接、关闭隐式事务、无外层事务，单批执行 [UserLastGrantFixture.sql](../../../tests/Graduation.Tests/Sql/UserLastGrantFixture.sql)。无参数，无 DDL，无需重跑迁移或种子。执行期间请避免并发操作 admin。
- 脚本取 `Graduation.Write.v1` 锁，确认 admin 启用、已完成首次改密、有停用权限且为唯一可用的 role.grant 持有人，再用原安全版本和 RV 调用 UserChange 停用本人。仅接受 RoleEnsureGrantAccess 抛出的 51074，若意外成功则回滚并报错。事后复核原账号、启用及改密状态、SessionVersion、RV 和两项权限。
- 据主会话回传，部署者在 `Graduation_Test` 独立复验通过。首次执行时临时读取器异常已在工具侧修正。复验返回 `PASS / 51074`，唯一授权账号 admin 的停用请求被拒。回滚后 `@@TRANCOUNT=0`、`XACT_STATE()=0`，`SessionVersion` 和 `RV` 均未变化。
- 结合前述越权请求被拒且目标版本未变的联调结果，第三项通过。#06 三项验收全部完成。

### 2026-12-17 · 最终审查修复离线回归（最终修订未重跑真实筛选回写）

- 用户管理的停用与启用写成功返回 303，并保留原列表的 `q`、`enabled`、`page`、`pageSize`；列表页与操作表单继续回写筛选分页。重置密码因需要直接展示一次性临时密码，保留原有的签发结果页流程。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0；新增 `ReviewContractTests.FilteredRedirectsAsync` 断言 `/users/{id}/disable` 与 `/users/{id}/enable` 的 303 精确保留 `q=alice&enabled=true&page=2&pageSize=10`。
- 未连接数据库。真实 TEST 的用户管理 303、筛选回显与并发版本冲突待主会话在 `Graduation_Test` 复测。

### 2026-12-17 · 最终交付状态

- 最终修订的 Release 构建、默认离线套件与专项 HTTP 回归通过。`ReviewContractTests.FilteredRedirectsAsync` 继续精确核对用户停用和启用后的 `303` 查询串。
- 最终修订没有重跑 `--users-sql` 的真实 TEST 用户管理筛选回写与并发版本冲突场景。工单此前依据真实 TEST 记录勾选的用户管理验收保留，本轮的 303 回写修改仅由离线断言覆盖。

### 2026-12-17 · 真实浏览器验收发现并修复用户列表渲染错误

- 使用真实 Edge 登录管理员访问 `/users?q=S01` 时返回 500。服务端日志定位为 Razor `FormTagHelper` 拒绝同时使用显式 `action` 与 `asp-route-*`，导致只要列表中存在启用或停用账号，页面渲染就失败。
- 根因修复：`Views/Users/Index.cshtml` 的停用和启用表单改为 `asp-action` 加 `asp-route-id`，保留搜索词、状态、页码和每页条数。页面恢复 200，并生成 `/users/{id}/disable?q=...`、`/users/{id}/enable?q=...`，过滤条件随操作回写。
- 扩展 `ReviewContractTests.FilteredRedirectsAsync`：用包含启用与停用两行的离线存储渲染用户列表，断言两种操作表单均成功生成且保留筛选条件。Release 构建 0 错误、0 警告，默认离线套件全部通过。
- 更新并发布验收程序后，真实 Edge 浏览器端到端验收 43 项全部通过，确认管理员可正常检索用户并看到停用、重置与分配角色入口。
