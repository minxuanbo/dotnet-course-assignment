# 毕设报名管理系统

基于 .NET 10、ASP.NET Core MVC、Razor 和 SQL Server 2022 的本科毕业设计师生双选系统。

教师可以发布和指导课题，学生可以报名和查看结果，教师完成审核与退出办理。

## 功能

- 账号认证：登录、首次改密、本人改密、登出、会话失效与登录失败限制。
- 用户与权限：用户管理、角色管理、权限点启停和角色授权。
- 批次管理：学年、志愿数、报名与审核时间窗、报名开关和先后顺序限制。
- 课题管理：发布、编辑、撤回、提前停止报名、课题检索和个人收藏。
- 学生报名：提交陈述、可选 PDF、修改待审陈述、主动撤回与志愿额度控制。
- 审核与退出：名单查看、通过、不通过、二次确认退出和异常更正。
- 联合指导：邀请、接受、拒绝、退出联指、移除联指和移交主指导。
- 结果与统计：结果公布、我的毕设、我指导的学生、全局统计和 XLSX 导出。
- 日志与安全：操作日志、退出记录、统一写锁、行版本并发控制和响应禁用缓存。

## 技术栈

| 项目 | 作用 |
|---|---|
| `Graduation.Domain` | 账号等基础领域模型 |
| `Graduation.Application` | 用例接口、输入输出和认证契约 |
| `Graduation.Infrastructure` | SQL Server 存储实现、连接检查和异常映射 |
| `Graduation.Web` | MVC 控制器、Razor 视图、Cookie 会话、权限过滤与文件导出 |
| `Graduation.Tests` | 离线 HTTP 回归、部署计划和真实库验收入口 |

## 目录

```text
.
├── database/                      数据库建表、存储过程、授权和种子脚本
├── doc/                           设计方案、答辩参考资料、工单证据和页面预览
│   ├── preview/                   页面截图和离线前端预览
│   └── scratch/                   工单、规格和验收记录
├── output/                        可直接运行的发布程序与运行依赖
├── src/                           分层应用程序源码
│   ├── Graduation.Application/    用例接口、输入输出和认证契约
│   ├── Graduation.Domain/         账号等基础领域模型
│   ├── Graduation.Infrastructure/ SQL Server 存储实现、连接检查和异常映射
│   └── Graduation.Web/            MVC 控制器、Razor 视图、Cookie 会话、权限过滤与文件导出
├── tests/                         自动化测试、部署工具和验收脚本
├── third_party/                   第三方依赖与许可证
├── Graduation.sln
├── Initialize-AuthDatabase.ps1    数据库初始化脚本
└── README.md
```

## 运行

需要 .NET 10 SDK、SQL Server 2022 和受信任的 HTTPS 证书。
首次使用 HTTPS 时执行：

```powershell
dotnet dev-certs https --trust
```

### 1. 准备运行程序

`output/` 已包含可直接运行的程序，需要重新生成时执行：

```powershell
dotnet publish src/Graduation.Web -c Release -o output -p:DebugType=None
```

### 2. 初始化数据库

只在空数据库首次使用时执行。
```powershell
$env:ConnectionStrings__Graduation = '<数据库应用连接串>'
./Initialize-AuthDatabase.ps1 -Interactive
```

### 3. 启动程序

```powershell
$env:ConnectionStrings__Graduation = '<数据库应用连接串>'
$env:ASPNETCORE_URLS = 'https://localhost:7141'
.\output\Graduation.Web.exe
```

## 默认账号

| 账号 | 角色 | 默认密码 |
|---|---|---|
| `admin` | 管理员 | `dotnetadmin` |
| `T01`、`T02`、`T03` | 教师 | `dotnetuser` |
| `S01`、`S02`、`S03`、`S04`、`S05` | 学生 | `dotnetuser` |

## 外部代码与许可证

项目使用以下第三方组件，原始许可证与声明文件保存在 `third_party/`。

| 组件 | 版本 | 来源地址 | 许可证 |
|---|---|---|---|
| Microsoft.Data.SqlClient | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT；随附 NOTICE 含 SNI 条款 |
| Microsoft.Bcl.Cryptography | 10.0.16 | [dotnet/dotnet@70751fc](https://github.com/dotnet/dotnet/tree/70751fcf866e05a69b085a8d9e233b5da81aef80) | MIT |
| Microsoft.Data.SqlClient.Extensions.Abstractions | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT |
| Microsoft.Data.SqlClient.Internal.Logging | 8.0.0 | [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT |
| Microsoft.Data.SqlClient.SNI.runtime | 8.0.0 | [项目页](https://aka.ms/sqlclientproject) | 微软软件许可条款（非 MIT） |
| Microsoft.SqlServer.Server | 1.0.0 | [dotnet/SqlClient](https://github.com/dotnet/sqlclient) | MIT |
| Microsoft.Extensions.Caching.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Caching.Memory | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Logging.Abstractions | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Options | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| Microsoft.Extensions.Primitives | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Configuration.ConfigurationManager | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Diagnostics.EventLog | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Security.Cryptography.Pkcs | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Security.Cryptography.ProtectedData | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |
| System.Threading.RateLimiting | 10.0.15 | [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT |

## AI 使用声明

本项目由 Codex 作为辅助工具，参与架构与数据库设计草案、ASP.NET Core MVC 页面、自动化测试。
