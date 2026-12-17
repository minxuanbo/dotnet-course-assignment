# 03: 用三类种子账号登录并安全登出

**What to build:** 在隔离的 SQL Server 开发库建立最小认证路径，三类用户均可登录、刷新和登出。

**Blocked by:** [#01 从空目录启动 Web 登录页](01-local-start.md)

**Status:** done

**范围**　基础交付 · 环境与登录 · 第 13 周  
**需求**　A1 · T1 · T2 · T3 · T5 · 交付 D2 · P01  
**验证**　V01 · N04 · U01 · U03 · U04 · U05 · U09  
**关联**　[用户故事 03](../spec.md#user-stories) · [设计 §5、§6、§8](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为系统用户，我希望使用测试账号进入工作区并安全登出，以便确认自己的身份和会话有效。

## 验收条件

- [x] 使用可重建的隔离 SQL Server 库完成首先需要的用户、角色、权限及双向关联数据，供后续功能增量扩展。种入三角色、26 个权限点、1 管理员、3 教师、5 学生和专业资料。
- [x] 账号密码按独立盐散列，初始凭据只在本地交付。登录错误统一提示并限制连续失败。初始改密限制与 #05 衔接，测试可用预先完成改密的账号。
- [x] 浏览器登录后显示本人姓名和受保护工作区，刷新保持会话，匿名访问回登录页。Cookie 仅限 HTTPS、HttpOnly、SameSite=Lax，空闲 30 分钟失效。
- [x] 服务端从有效角色求权限并集。登出后重放旧票据失败，变更请求缺防伪令牌被拒。保存三身份的集成测试记录。

## 对照原设计验证

- **V01**　三个角色分别登录、刷新、改密和登出。旧密码失败，新密码成功，过期会话不能继续使用

## 交接

直接依赖这项工作的后续工单有 [#04 验证应用接入既有数据库](04-remote-smoke.md)、[#05 完成首次改密和本人改密](05-change-password.md)、[#07 新增角色并配置权限集合](07-role-permissions.md)、[#08 设置学年、志愿数和两个时间窗](08-batch-windows.md)。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · HTTPS 与隔离 SQL Server 验收

- 环境为 Windows、.NET SDK 10.0.401、ASP.NET Core 10.0.12、SQL Server 2022 Developer Linux 16.0.4335.5 和独立 Graduation_Test。本机 HTTPS 使用已信任的开发证书。SQL 连接使用 `Encrypt=Mandatory;TrustServerCertificate=False`，精确固定实际公开叶证书，SHA-256 为 `0386693ED5DBC490071BC075D21DDE4640006302C7E1127EFC83E4090433227E`。[SqlClient v8.0.0 连接属性源码](https://raw.githubusercontent.com/dotnet/SqlClient/v8.0.0/doc/snippets/Microsoft.Data.SqlClient/SqlConnectionStringBuilder.xml)
- 原授权操作代理通过进程标准输入部署，结果为 3 角色、26 权限、9 账号、3 教师、5 学生、2 专业、9 个不同散列。单库应用身份实测可执行 5 个指定过程。8 张基表直接 SELECT 均返回 229，建表返回 262。种子逐户调用 Identity PasswordHasher 生成独立随机盐，应用与种子口令经仓库外 ACL 配置传入。[Identity PasswordHasher 10.0.12 源码](https://raw.githubusercontent.com/dotnet/aspnetcore/v10.0.12/src/Identity/Extensions.Core/src/PasswordHasher.cs)
- `dotnet restore Graduation.sln --source https://api.nuget.org/v3/index.json` 成功，`dotnet build Graduation.sln -c Release --no-restore` 为 0 个警告、0 个错误。安装包固定 Microsoft.Data.SqlClient 8.0.0，并提升 Microsoft.Bcl.Cryptography 至 10.0.16。NuGet.org 上 `dotnet list Graduation.sln package --vulnerable --include-transitive --source https://api.nuget.org/v3/index.json` 未报告易受攻击的项目依赖。宿主机共享运行时仍为 10.0.12，README 标明部署安全补丁要求。[Microsoft 安全公告](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)
- `dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过 5 项本机 HTTP 检查。匿名工作区和写请求的新增断言先失败，再通过认证中间件与受保护路由修复。自带 Kestrel 监听随机端口，覆盖中文标签、保留账号、无数据库时返回 503、匿名进入工作区跳转及匿名登出 401、缺令牌 400。
- `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --sql <本机 ACL 配置路径>` 全部通过。管理员 admin、教师 T01、学生 S01 分别登录后看到本人姓名、可刷新，未授权权限返回 403。会话 Cookie 为 Secure、HttpOnly、SameSite=Lax、主机限定。缺令牌登出返回 400，原会话仍有效。正常登出清 Cookie，同账号另一客户端和旧票据重放都回登录页。
- S05 的临时密码只进入改密页或登出，其他访问被拦截。未知账号和错误密码提示一致，连续五次后同账号返回 429。空闲测试先复现默认半程滑动续期造成的提前失效。改为每次成功校验后续期，最后活跃后 29 分钟仍可用，超过 30 分钟的旧票据被拒。
- #05 接续 `/account/password`，由 `IAccountAuthStore` 读取本人散列并根据安全版本条件改密。改密过程复核启用账号与 `account.self`，一次更新散列、清除首次改密标记并递增安全版本。实际改密表单及 V01 的旧密码失败、新密码登录与改密后跨会话失效由 #05 验收。Dev 和 Demo 本轮未初始化。

### 2026-12-17 · 最终审查修复离线回归（最终修订未重跑真实限流压测）

- 在 `codex/graduation-review-fixes` 工作树修复登录限流为只统计失败：同一账号五分钟内连续失败 5 次或同一规范化来源地址失败 30 次后阻断，成功登录不消耗失败额度并清除该账号连续失败；账号键去首尾空白且不区分大小写，来源 IP 经 `MapToIPv6()` 规范化。
- 清除进程级 `ConnectionStrings__Graduation` 后，`dotnet build Graduation.sln -c Release --no-restore -v:minimal` 通过（5 个项目、0 错误、0 警告）；默认离线套件退出码 0，全部 PASS。新增断言覆盖成功登录不清零前不消耗额度、成功清零连续失败、达 5/30 阈值仍然阻断、账号与来源隔离、429 响应 `no-store`，以及全局 `no-store` 覆盖 200/302/303/400/401/403/404/500。
- 未连接数据库。真实 TEST/HTTPS 下的限流窗口、来源地址和 429 表现待主会话在隔离库使用夹具账号复测，不改为直接压测共享种子账号。

### 2026-12-17 · 最终交付状态

- 最终修订的 Release 构建、默认离线套件和全部专项 HTTP 回归再次通过。登录限流在离线断言中覆盖成功不消耗失败额度、成功清除连续失败、账号 5 次与来源 30 次阈值隔离及 `429` 无缓存。
- 最终修订没有追加真实 TEST 环境下的专用限流压测，已有三类种子账号真实登录验收属于此前提交。本票保留既有验收记录，最终限流修改的验证范围以离线回归为准。
