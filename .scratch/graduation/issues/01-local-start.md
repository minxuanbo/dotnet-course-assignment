# 01: 从空目录启动 Web 登录页

**What to build:** 在开发机安装或复用 .NET 10 SDK，启动毕业设计报名系统并看到中文登录页。

**Blocked by:** None (can start immediately)

**Status:** done

**范围**　基础交付 · 环境与登录 · 第 13 周  
**需求**　T1 · T5 · P01  
**验证**　U03 · U04 · U05 · U09  
**关联**　[用户故事 01](../spec.md#user-stories) · [设计 §5、§6、§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为开发者，我希望用已有设计创建可重复构建的应用，以便让后续每项功能都有可运行的入口。

## 验收条件

- [x] 核对 SDK 清单，记录可用版本和还原步骤，保留已有运行时。
- [x] 交付包含 Web、应用、领域、基础设施和测试项目的 .sln。新目录可还原、Release 构建和执行首个 HTTP 测试。
- [x] 浏览器打开 HTTPS 入口能看到有标签和即时校验的登录表单。未配置数据库时不伪造登录成功，不暴露堆栈和连接信息。
- [x] 移除默认示例页面和无关菜单。保存从空目录到页面可见的操作记录。

## 交接

直接依赖这项工作的后续工单有 [#03 用三类种子账号登录并安全登出](03-first-session.md)。

## Comments

### 2026-12-16 · Windows 本地验收

- 复用 .NET SDK `10.0.401` 和 ASP.NET Core 运行时 `10.0.12`。工单原先记录的 SDK 缺失来自旧机。运行 `dotnet --version`、`dotnet --list-runtimes` 核对，保留已有运行时。
- 从集成基线创建 `Graduation.sln` 和 Web、Application、Domain、Infrastructure、Tests 五个项目。Web 使用 MVC 与 Razor，页面只有登录入口，无示例页面和菜单。应用、领域和基础设施项目保留 §8.1 的层引用，业务与 SQL 接入由后续工单补充。
- 在临时空目录复制源码，使用独立包路径运行 `dotnet restore Graduation.sln --packages <临时目录>`，五个项目均成功还原。`dotnet build Graduation.sln -c Release --no-restore` 构建成功，0 个警告、0 个错误。项目无额外 NuGet 包。
- `dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过 4 项真实 HTTP 测试。测试进程使用本机 Kestrel 的随机端口。红灯依次观测到 GET 404、空密码 POST 405、服务不可用 POST 501、缺防伪令牌已返回 400 但无响应文案。绿灯分别验证中文表单 200、空密码 400 且保留账号、服务不可用 503 且不发会话或重定向、防伪校验失败 400 且有可读提示。请求中的输入为合成测试数据。
- 使用 `dotnet dev-certs https --trust` 信任本机已有开发证书，`dotnet dev-certs https --check --trust` 复核成功。Edge `159.0.4402.55` 打开临时 HTTPS 入口得到 200。使用 1366 × 768 视口确认中文标签、必填标记和密码框，使用 Tab 验证失焦提示、输入后清除以及提交后聚焦第一个错误字段。390 × 844 视口无横向溢出。完整提交显示 503 通用提示，账号保留、密码清空。初次浏览器脚本调用 `blur()` 未触发预期验证，启用浏览器焦点并改用 Tab 事件后通过。
- [README](../../../README.md) 保留从纯源码还原、测试到启动 HTTPS 页面的复现命令。正式 SQL Server、种子账号、真实登录和登出尚未接入，由 #02–#04 跟进。#01 未访问数据库或写入数据库凭据。
