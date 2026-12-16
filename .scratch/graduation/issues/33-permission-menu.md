# 33: 同一入口按有效权限显示菜单

**What to build:** 复用登录和共享布局，按当前权限集合展示导航，验证即时撤权。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S1 · T3 · P01  
**验证**　U01  
**关联**　[用户故事 33](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为多角色用户，我希望从统一入口只看到已授权的导航，以便快速进入可办理的页面。

## 验收条件

- [x] 三个角色共用同一登录入口，多角色菜单合并且去重。授予和移除权限后刷新即更新。
- [x] 仅有菜单可见性不授予访问权。直接请求无权页面仍被拒。已有行为满足时仅补回归证据。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · S1 统一入口与动态菜单

基于集成 `d75b37c`，前置 #28 已完成。现有 `CookieSessionEvents` 每次请求重读有效权限，共享布局按该集合渲染 [_Navigation](../../../src/Graduation.Web/Views/Shared/_Navigation.cshtml)。本票只补测试与验收记录，未改业务代码或数据库。

**本次无库实测**　Windows、.NET SDK 10.0.401、Kestrel HTTPS，使用本机受信任的 localhost 开发证书。[菜单测试](../../../tests/Graduation.Tests/MenuHttpTests.cs) 仅用内存账号和有效权限替代认证存储，走实际登录表单、防伪令牌、密码校验、Cookie、MVC 授权和 Razor 页面。未接入测试账号时登录返回 503，夹具未返回新增权限时断言报告缺少 `/roles`。接入对应数据后通过。

1. 学生、管理员、教师分别通过 `/login` 登录，均以 303 转到 `/workspace`。核对主导航全部链接及数量，依次为 4、5、5 项。
2. 同一教师会话增加 `topic.catalog` 和 `role.grant` 后刷新，原教师菜单保留，新增角色管理。两种课题浏览权限只产生一个目录链接。此时直访 `/roles/new` 返回 403。再增加 `role.manage` 后角色管理仍只有一个，新建页返回 200。移除附加权限后，刷新前直访 `/roles/new` 与 `/roles` 均为 403，刷新后恢复原 5 项。
3. 执行 `dotnet.exe build Graduation.sln -c Release --no-restore` 得到 0 警告、0 错误。运行 `dotnet.exe tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll`，无参数 20 项、`--roles-http` 1 项、`--menu-http` 3 项均通过。

**复用隔离库证据**　[#28 TEST 日志](../evidence/28/release-sql.txt) 第 99–103 行记录三类账号登录与刷新，第 118–122 行记录 #09 真实双角色授权和移除，同一会话批次页 403 → 200 → 403、旧表单 403、教师发布页持续 200。已核对 `4477520` 至 `d75b37c` 的 `src` 和 `database` 无差异。本次未连接数据库或复跑有状态用例。两项验收均完成。
