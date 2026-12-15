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

- [x] 记录服务端主机、非默认端口 1344、经确认的引擎及版本、目标库名、访问路径和证书信任方式。未确认的值逐项注明，不能凭端口推断引擎。
- [ ] 确认谁可建表、谁可执行应用过程、谁可只读查库。约定通过本机密钥配置交付，工单、截图、仓库均不含口令。
- [x] 标明开发、演示和可清理测试数据各自的数据库边界。未授权的库不执行建表、重置、故障注入或压测。无需重装容器。

## 交接

直接依赖这项工作的后续工单有 [#04 验证应用接入既有数据库](04-remote-smoke.md)。

## Comments

### 2026-12-16 · 实例与三库复核

- **访问与版本。** 据授权复核结果，`tcp:l.kpoier.com,1344` 已在复核 TDS 证书指纹后通过单进程临时加密连接。实例实测为 SQL Server 2022 Developer 64-bit（Linux），版本 `16.0.4335.5`。
- **库与用途。** `Graduation_Dev`（开发）、`Graduation_Demo`（演示）和 `Graduation_Test`（可清理功能测试）在创建前均不存在，创建后均为 `ONLINE`，无业务表数据。三库仅供本作业使用，建表和清理须在获准的作业库内进行，禁止访问未经授权的其他库。整个共享实例禁止故障注入及压测，包含 `Graduation_Test`。
- **权限与交付。** 已验证管理员具备建库权限，以及在三个作业库内建表、执行和查询的权限。应用账号及实际库级映射留待 [#03](03-first-session.md) 落实。部署身份仅在获准库内执行 DDL，应用身份仅授予目标库指定过程的 `EXECUTE`，禁止复用管理员身份。演示查库的独立 `SELECT` 授权仍待核验，凭据通过本机秘密配置单独交付，工单、截图、仓库和日志不记录原始凭据或完整连接串。第二项验收待这些身份与授权确认后勾选。
- **TLS 验收。** 用户接受开发时使用自签证书，本次放行仅用于已经复核指纹的临时单进程开发连接。应用长期连接仍要求 `Encrypt=Mandatory;TrustServerCertificate=false`。首次探测的证书主机名和信任链问题仍待整改，正式验收由 [#04](04-remote-smoke.md) 从应用宿主机验证证书信任后完成。

### 2026-12-15 · 首次探测与本机 SQL Server 核对

- **首次探测。** Windows 宿主机用 `TcpClient` 连接 1344 成功。直接发起 TDS 8.0 TLS 握手时，对端在返回证书前关闭连接。TDS 7.x PRELOGIN 返回 `ENCRYPT_ON (0x01)` 并通告 `16.0.4335.0`，随后 Windows `SslStream` 校验返回 `RemoteCertificateNameMismatch` 和 `RemoteCertificateChainErrors`。首次探测止于登录前。[TDS PRELOGIN 协议](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-tds/60f56408-0188-4cd5-8b90-25c6f2423868)
- **首次证书对照。** SQL 端点证书的 Subject 和 Issuer 均为 `CN=SSL_Self_Signed_Fallback`，提供的公开叶证书为 `CN=l.kpoier.com`、由 Let's Encrypt 签发，两者精确比对失败。正式接入需配置覆盖 `l.kpoier.com` 且应用宿主机可验证的证书链。[Microsoft SqlClient 加密与证书校验](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation?view=sql-server-ver16)
- **官方客户端。** 设计选用的驱动为 NuGet.org 的 `Microsoft.Data.SqlClient`。确定与 `net10.0` 兼容的受支持稳定版后，在 `Graduation.Infrastructure` 项目目录用 `dotnet package add Microsoft.Data.SqlClient --version <版本>` 固定依赖。已核对官方包与命令，未在本票改动项目依赖或验证还原。[NuGet 官方包](https://www.nuget.org/packages/Microsoft.Data.SqlClient) · [.NET 10 CLI](https://learn.microsoft.com/dotnet/core/tools/dotnet-add-package)
- **本机最短路线。** .NET SDK 为 `10.0.401`，当前进程非管理员。PATH 无 `SqlLocalDB`、`docker`、`sqlcmd`，常规 SQL Server 安装目录及 LocalDB 的 `Installed Versions` 注册表项未找到，`wsl --list --quiet` 未发现可用发行版。微软签名有效的 SQL Server 2022 LocalDB 独立 MSI（`16.0.1000.6`）已用 Windows Installer 只读核实 `ALLUSERS=1`，需要整机安装，当前没有已验证的用户级安装路线。最短路径是管理员仅预装 SQL Server 2022 Express LocalDB，之后普通账户执行 `SqlLocalDB.exe create GraduationLocal 16.0 -s` 和 `SqlLocalDB.exe info GraduationLocal`，用 Windows 身份连接 `(localdb)\GraduationLocal`，在私有实例建可重建的测试库并实跑 #03。安装及应用连接均未执行。LocalDB 的本机命名管道可用于功能和事务验证。需完整实例、TCP/TLS 验收、故障注入或压测时，使用与共享实例独立且获准的 SQL Server Developer 环境。现机无现成容器路线，启用 WSL 的官方安装流程需要管理员。[LocalDB 安装](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb?view=sql-server-ver16) · [SqlLocalDB 命令](https://learn.microsoft.com/en-us/sql/tools/sqllocaldb-utility?view=sql-server-ver16) · [MSI 安装范围](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context) · [WSL 安装](https://learn.microsoft.com/windows/wsl/install)

本票保留 `ready-for-human`，待 #03 落实数据库身份。
