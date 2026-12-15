# 毕设报名管理系统

## 本地启动登录页

在 Windows PowerShell 中进入包含 `Graduation.sln` 的源码目录，使用 .NET 10 SDK。若已安装 SDK，仅需核对版本。仅在本机开发证书尚未受信任时执行 `dotnet dev-certs https --trust`，并确认系统提示。

```powershell
dotnet --version
dotnet --list-runtimes
dotnet restore Graduation.sln
dotnet build Graduation.sln -c Release --no-restore
dotnet run --project tests/Graduation.Tests -c Release --no-build
dotnet dev-certs https --check --trust
dotnet run --project src/Graduation.Web -c Release --no-build --urls https://localhost:7141
```

打开 <https://localhost:7141/login>。将光标移出空字段，字段下方会显示必填提示。HTTP 测试通过本机 Kestrel 的随机端口执行，任一断言失败时命令返回非零退出码。

当前交付登录入口与表单校验。填写完整后页面提示“登录服务暂不可用，请稍后重试。”并返回 HTTP 503。真实登录、登出和种子账号见 [#03](.scratch/graduation/issues/03-first-session.md)。

## AI 与依赖

Codex 参与了 #01 的解决方案骨架、MVC 登录页、即时校验、HTTP 测试和本地验证。#01 使用 .NET 10 和 ASP.NET Core 10 共享框架，项目无额外 NuGet 包。
