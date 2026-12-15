# 02: 确认现有 SQL Server 的接入范围

**What to build:** 为现有 l.kpoier.com:1344 整理可供开发者使用的接入说明和凭据获取方式。

**Blocked by:** None (can start immediately)

**Status:** ready-for-human

**范围**　基础交付 · 环境与登录 · 第 13 周  
**需求**　T1 · T2 · T4  
**验证**　按下列验收条件留证  
**关联**　[用户故事 02](../spec.md#user-stories) · [设计 §5、§6、§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为数据库负责人，我希望为应用和测试划清可用范围，以便保护同一实例上的其他数据。

## 验收条件

- [ ] 记录服务端主机、非默认端口 1344、经确认的引擎及版本、目标库名、访问路径和证书信任方式。未确认的值逐项注明，不能凭端口推断引擎。
- [ ] 确认谁可建表、谁可执行应用过程、谁可只读查库。约定通过本机密钥配置交付，工单、截图、仓库均不含口令。
- [x] 标明开发、演示和可清理测试数据各自的数据库边界。未授权的库不执行建表、重置、故障注入或压测。无需重装容器。

## 交接

直接依赖这项工作的后续工单有 [#04 验证应用接入既有数据库](04-remote-smoke.md)。

## Comments

### 2026-12-15 · 访问边界与本机 SQL Server 核对

- **访问路径与证据。** 负责人确认 `l.kpoier.com:1344` 指向既有共享实例，容器配置为 Developer。从 Windows 宿主机用 `TcpClient` 连接 1344 成功。直接发起 TDS 8.0 TLS 握手时，对端在返回证书前关闭连接。按 TDS 7.x 发起 PRELOGIN 后，服务端回报全程加密 `ENCRYPT_ON (0x01)`，并通告版本 `16.0.4335.0`。这个通告与 SQL Server 2022 的 16.x 系列相符，实际引擎、版本和 Edition 仍待负责人从实例确认。Windows `SslStream` 校验 `l.kpoier.com` 时同时返回 `RemoteCertificateNameMismatch`、`RemoteCertificateChainErrors`，同一结果也由独立探测复核。探测在登录前停止，未发送登录包或口令，三库未创建，#04 未执行。[TDS PRELOGIN 协议](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-tds/60f56408-0188-4cd5-8b90-25c6f2423868) · [SQL Server 2022 版本系列](https://learn.microsoft.com/en-us/sql/sql-server/install/hardware-and-software-requirements-for-installing-sql-server-2022?view=sql-server-ver16)
- **远端 TLS。** 连接目标为 `tcp:l.kpoier.com,1344`，保留 `Encrypt=Mandatory;TrustServerCertificate=false`。请实例负责人配置名称覆盖 `l.kpoier.com` 且应用宿主机可验证的证书链，再从宿主机复验。独立探测报告，SQL 端点证书的 Subject 和 Issuer 均为 `CN=SSL_Self_Signed_Fallback`，提供的公开叶证书为 `CN=l.kpoier.com`、由 Let's Encrypt 签发，两者精确比对失败。当前公开叶证书无法用于 `ServerCertificate` 固定验证。若今后采用固定方式，须经可信渠道确认 SQL 端点实际使用的公开叶证书，并使用受支持的 SqlClient 版本验证精确匹配，轮换时同步更新。[Microsoft SqlClient 加密与证书校验](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation?view=sql-server-ver16)
- **库与授权。** 负责人明确授权在同一实例创建三个仅供作业使用的隔离库。拟用 `Graduation_Dev` 开发和种入开发数据，`Graduation_Demo` 保留演示数据，`Graduation_Test` 存放可清理测试数据并执行常规功能验证。仅在明确授权的作业库内建表及清理，禁止访问其他未经授权的库。整个共享实例禁止故障注入及压测，包含 `Graduation_Test`。对其他库的处理及实例重部署均不在授权范围内。
- **数据库身份待落实。** 实例负责人确认三个库名可用并完成建库。由其指定的部署身份仅在获准的作业库执行建表、改表与部署过程，应用身份仅对所在库指定过程有 `EXECUTE` 权限，演示查库使用独立身份，仅对批准对象授予 `SELECT`。实际登录、库级映射及授权待确认。应用配置由负责人另行通过本机秘密配置交付，应用身份禁止使用 SA。工单、截图、仓库和日志不记录原始凭据或完整连接串。[SQL Server 权限](https://learn.microsoft.com/en-us/sql/relational-databases/security/permissions-database-engine)
- **官方客户端。** 设计选用的驱动为 NuGet.org 的 `Microsoft.Data.SqlClient`。确定与 `net10.0` 兼容的受支持稳定版后，在 `Graduation.Infrastructure` 项目目录用 `dotnet package add Microsoft.Data.SqlClient --version <版本>` 固定依赖。已核对官方包与命令，未在本票改动项目依赖或验证还原。[NuGet 官方包](https://www.nuget.org/packages/Microsoft.Data.SqlClient) · [.NET 10 CLI](https://learn.microsoft.com/dotnet/core/tools/dotnet-add-package)
- **本机最短路线。** .NET SDK 为 `10.0.401`，当前进程非管理员。PATH 无 `SqlLocalDB`、`docker`、`sqlcmd`，常规 SQL Server 安装目录及 LocalDB 的 `Installed Versions` 注册表项未找到，`wsl --list --quiet` 未发现可用发行版。微软签名有效的 SQL Server 2022 LocalDB 独立 MSI（`16.0.1000.6`）已用 Windows Installer 只读核实 `ALLUSERS=1`，需要整机安装，当前没有已验证的用户级安装路线。最短路径是管理员仅预装 SQL Server 2022 Express LocalDB，之后普通账户执行 `SqlLocalDB.exe create GraduationLocal 16.0 -s` 和 `SqlLocalDB.exe info GraduationLocal`，用 Windows 身份连接 `(localdb)\GraduationLocal`，在私有实例建可重建的测试库并实跑 #03。安装及应用连接均未执行。LocalDB 的本机命名管道可用于功能和事务验证。需完整实例、TCP/TLS 验收、故障注入或压测时，使用与共享实例独立且获准的 SQL Server Developer 环境。现机无现成容器路线，启用 WSL 的官方安装流程需要管理员。[LocalDB 安装](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb?view=sql-server-ver16) · [SqlLocalDB 命令](https://learn.microsoft.com/en-us/sql/tools/sqllocaldb-utility?view=sql-server-ver16) · [MSI 安装范围](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context) · [WSL 安装](https://learn.microsoft.com/windows/wsl/install)

本票保留 `ready-for-human`。本机功能验证可先走私有 LocalDB。共享实例接入需先完成 TLS 身份校验，再由负责人确认引擎与库名、建库并落实最小权限和独立秘密交付。#04 仍按自身前置条件执行。
