# 第三方组件与许可证审计

本表按最终五个 `packages.lock.json` 与 `dotnet list Graduation.sln package --include-transitive` 的结果登记。审计环境为 Windows、.NET SDK 10.0.401，本机 NuGet 缓存位于 `%USERPROFILE%\.nuget\packages`。

`Graduation.Application` 与 `Graduation.Domain` 无 NuGet 依赖；`Graduation.Infrastructure` 直接引用 `Microsoft.Data.SqlClient 8.0.0` 与 `Microsoft.Bcl.Cryptography 10.0.16`，其余 15 个包为锁文件解析出的传递依赖。`Microsoft.Bcl.Cryptography 10.0.16` 覆盖 SqlClient 要求的传递版本 `10.0.15`，用于修复 [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg)。

## 包清单

16 个包在 `.nuspec` 中声明 MIT，1 个包（`Microsoft.Data.SqlClient.SNI.runtime`）随包附带微软软件许可条款。下表“原始文件”列均为本目录内相对路径。

| 组件 | 依赖类型 | 上游地址与精确版本 | 许可 | 随源码保留的原始文件 |
|---|---|---|---|---|
| Microsoft.Data.SqlClient | 直接 | [NuGet 8.0.0](https://www.nuget.org/packages/Microsoft.Data.SqlClient/8.0.0) · [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT；包内 `NOTICE.txt` 另含 SNI 微软许可条款 | [LICENSE](Microsoft.Data.SqlClient/8.0.0/LICENSE)、[NOTICE.txt](Microsoft.Data.SqlClient/8.0.0/NOTICE.txt) |
| Microsoft.Bcl.Cryptography | 直接 | [NuGet 10.0.16](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) · [dotnet/dotnet@70751fc](https://github.com/dotnet/dotnet/tree/70751fcf866e05a69b085a8d9e233b5da81aef80) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Bcl.Cryptography/10.0.16/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Bcl.Cryptography/10.0.16/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Data.SqlClient.Extensions.Abstractions | 传递 | [NuGet 8.0.0](https://www.nuget.org/packages/Microsoft.Data.SqlClient.Extensions.Abstractions/8.0.0) · [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT | [LICENSE](Microsoft.Data.SqlClient.Extensions.Abstractions/8.0.0/LICENSE) |
| Microsoft.Data.SqlClient.Internal.Logging | 传递 | [NuGet 8.0.0](https://www.nuget.org/packages/Microsoft.Data.SqlClient.Internal.Logging/8.0.0) · [dotnet/SqlClient@4523605](https://github.com/dotnet/sqlclient/tree/4523605a9eaebd1f21ba222df5fd2a172e86ee89) | MIT | [LICENSE](Microsoft.Data.SqlClient.Internal.Logging/8.0.0/LICENSE) |
| Microsoft.Data.SqlClient.SNI.runtime | 传递 | [NuGet 8.0.0](https://www.nuget.org/packages/Microsoft.Data.SqlClient.SNI.runtime/8.0.0) · [项目页](https://aka.ms/sqlclientproject) | 微软软件许可条款（非 MIT） | [LICENSE.txt](Microsoft.Data.SqlClient.SNI.runtime/8.0.0/LICENSE.txt) |
| Microsoft.SqlServer.Server | 传递 | [NuGet 1.0.0](https://www.nuget.org/packages/Microsoft.SqlServer.Server/1.0.0) · [dotnet/SqlClient](https://github.com/dotnet/sqlclient) | MIT | [LICENSE](Microsoft.SqlServer.Server/1.0.0/LICENSE) |
| Microsoft.Extensions.Caching.Abstractions | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.Caching.Abstractions/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.Caching.Abstractions/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.Caching.Abstractions/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Extensions.Caching.Memory | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.Caching.Memory/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.Caching.Memory/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.Caching.Memory/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Extensions.DependencyInjection.Abstractions | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.DependencyInjection.Abstractions/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.DependencyInjection.Abstractions/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Extensions.Logging.Abstractions | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.Logging.Abstractions/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.Logging.Abstractions/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Extensions.Options | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.Options/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.Options/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.Options/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Extensions.Primitives | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/Microsoft.Extensions.Primitives/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](Microsoft.Extensions.Primitives/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](Microsoft.Extensions.Primitives/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| System.Configuration.ConfigurationManager | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/System.Configuration.ConfigurationManager/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](System.Configuration.ConfigurationManager/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](System.Configuration.ConfigurationManager/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| System.Diagnostics.EventLog | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/System.Diagnostics.EventLog/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](System.Diagnostics.EventLog/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](System.Diagnostics.EventLog/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| System.Security.Cryptography.Pkcs | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](System.Security.Cryptography.Pkcs/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](System.Security.Cryptography.Pkcs/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| System.Security.Cryptography.ProtectedData | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/System.Security.Cryptography.ProtectedData/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](System.Security.Cryptography.ProtectedData/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](System.Security.Cryptography.ProtectedData/10.0.15/THIRD-PARTY-NOTICES.TXT) |
| System.Threading.RateLimiting | 传递 | [NuGet 10.0.15](https://www.nuget.org/packages/System.Threading.RateLimiting/10.0.15) · [dotnet/dotnet@8e0f8ed](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7) | MIT；含第三方声明 | [LICENSE.TXT](System.Threading.RateLimiting/10.0.15/LICENSE.TXT)、[THIRD-PARTY-NOTICES.TXT](System.Threading.RateLimiting/10.0.15/THIRD-PARTY-NOTICES.TXT) |

## 核实方法、版权与传递依赖

- 每个版本均以对应 `.nupkg` 的 `.nuspec` 核对包名、版本、`license`、`projectUrl`、`repository`、`copyright` 和依赖关系。`.nuspec` 记录的版权方为 Microsoft Corporation（MIT 包声明 `© Microsoft Corporation. All rights reserved.`；MIT 正文版权行为 `.NET Foundation` 或 `.NET Foundation and Contributors`）。
- `Microsoft.Bcl.Cryptography 10.0.16`、`Microsoft.Extensions.* 10.0.15` 与 `System.* 10.0.15` 的 `.nupkg` 以 `license` 表达式声明 MIT，包内没有单独的 `LICENSE.TXT`；本目录的 `LICENSE.TXT` 使用仓库既有 `Microsoft.Bcl.Cryptography/10.0.16/LICENSE.TXT` 原文。其 `THIRD-PARTY-NOTICES.TXT` 均从本机 NuGet 缓存对应 `.nupkg` 逐字节提取：`Microsoft.Bcl.Cryptography 10.0.16` 的 SHA-256 为 `30223b42688d7bd349b4dcf0008ee14b4f2364a6a7fc504ee2e4276f873c7e20`；其余 11 个 `10.0.15` 包为 `6d15e10a101c6bfff2ab4429ed061bf76c456fc4b23ad6b03e0d0f8377148a21`。
- `Microsoft.Data.SqlClient` 8.0.0、`Extensions.Abstractions` 8.0.0、`Internal.Logging` 8.0.0 与 `Microsoft.SqlServer.Server` 1.0.0 的 `.nuspec` 均声明 MIT；前三者同属 `dotnet/sqlclient@4523605`，使用该仓库的 MIT 许可原文。`Microsoft.SqlServer.Server` 的 `.nupkg` 未附独立许可文件，保留同一上游仓库的 MIT 许可原文。
- `Microsoft.Data.SqlClient.SNI.runtime 8.0.0` 的 `LICENSE.txt` 从本机 NuGet 缓存 `.nupkg` 逐字节提取，SHA-256 为 `9335e8bad875dd7be4eebd55d2335eb6433d1cea61aadb3817af7807bef8932a`。它随 `Microsoft.Data.SqlClient` 传递进入 Web 和测试项目，交付与再分发时须遵守该文件。
- `THIRD-PARTY-NOTICES.TXT` 是各 .NET 包随附的第三方声明，包含 Apache 2.0、MIT、BSD、Unicode、ICU、zlib、W3C 等通知文本；文件内未检索到 GPL、AGPL 或 LGPL 文本。保留这些声明文件用于满足通知保留要求。
- 没有把第三方源代码复制进本项目源码，没有外部前端库或 Excel 第三方库；#50 的 XLSX 由 .NET 共享框架的 `System.IO.Compression` 与 `System.Xml.Linq` 生成。ASP.NET Core / .NET 10 共享框架由目标机器安装，不随 NuGet 锁文件分发。

## 特殊许可影响

`Microsoft.Data.SqlClient.SNI.runtime 8.0.0` 使用 **Microsoft Software License Terms — MICROSOFT.DATA.SQLCLIENT.SNI LIBRARY**，并非 MIT 或 OSI 开源许可。按包内原文：

- 只允许随开发的应用一起分发目标代码，不得作为独立产品分发或出租、共享。
- 分发时必须要求下游和最终用户遵守至少同等保护条款，并保留微软及其供应商的声明。
- 不得使用微软商标暗示微软背书，不得修改或以触发“Excluded License”的方式分发其源代码。
- 除第三方许可明确要求外，不得反向工程、反编译或反汇编，也不得绕过技术限制。

本项目通过 `Microsoft.Data.SqlClient` 使用其运行时组件，未修改或单独分发该组件。若将发布目录或运行包交给第三方，应同时保留本目录及 `Microsoft.Data.SqlClient/8.0.0/NOTICE.txt`。其余 16 个包未发现特殊 copyleft 或源码公开要求。
