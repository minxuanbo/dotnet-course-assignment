# 02: 确认现有 SQL Server 的接入范围

**What to build:** 为现有 l.kpoier.com:1344 整理可供开发者使用的接入说明和凭据获取方式。

**Blocked by:** None (can start immediately)

**Status:** done

**范围**　基础交付 · 环境与登录 · 第 13 周  
**需求**　T1 · T2 · T4  
**验证**　按下列验收条件留证  
**关联**　[用户故事 02](../spec.md#user-stories) · [设计 §5、§6、§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为数据库负责人，我希望为应用和测试划清可用范围，以便保护同一实例上的其他数据。

## 验收条件

- [x] 记录服务端主机、非默认端口 1344、经确认的引擎及版本、目标库名、访问路径和证书信任方式。未确认的值逐项注明，不能凭端口推断引擎。
- [x] 确认谁可建表、谁可执行应用过程、谁可只读查库。约定通过本机密钥配置交付，工单、截图、仓库均不含口令。
- [x] 标明开发、演示和可清理测试数据各自的数据库边界。未授权的库不执行建表、重置、故障注入或压测。无需重装容器。

## 交接

直接依赖这项工作的后续工单有 [#04 验证应用接入既有数据库](04-remote-smoke.md)。

## Comments

### 2026-12-16 · 实例与三库复核

- **访问与版本。** 据授权复核结果，`tcp:l.kpoier.com,1344` 已在复核 TDS 证书指纹后通过单进程临时加密连接。实例实测为 SQL Server 2022 Developer 64-bit（Linux），版本 `16.0.4335.5`。
- **库与用途。** `Graduation_Dev`（开发）、`Graduation_Demo`（演示）和 `Graduation_Test`（可清理测试）在创建前均不存在，创建后均为 `ONLINE`，建库时无业务表数据。三库仅供本作业使用。建表和清理须在获准的作业库内进行，禁止访问未经授权的其他库。故障注入、重建及负载测试限获批工单中的独立 `Graduation_Test`。执行前确认本轮独占该库，遵守工单限定的负载，测试操作仅触及该库，禁止实例级变更。开发库、演示库和共享业务库严禁执行上述操作。
- **#25 验收环境。** 用户批准本机免装 SQL Server。计划以本机 Release Web 连接远端专用 `Graduation_Test`，数据库与开发库同实例、同版本 `16.0.4335.5`，经真实网络测量并记录设备、版本和网络环境。沿用 1,000 题、10,000 份报名、每页 20 条、预热 20 次、10 个并发用户交替执行 200 次首屏和筛选请求，判据为 P95 ≤ 2 秒且无 5xx。报名每轮重建初态，由 20 名不同学生同时向有余量的课题提交，共 10 轮，P95 ≤ 3 秒且无 503。此次仅调整计划，尚未执行负载测试。[#25 测量目录响应和报名排队时间](25-response-time.md)
- **部署与凭据。** 根据 12 月 16 日的实测结果，`Graduation_Test` 的认证迁移成功。管理员具备建库及三个获准库内的建表、执行和查询权限，本次仅用于部署，凭据经 stdin 提供。环境秘密仅通过受本机 ACL 保护的配置或 stdin 交付。
- **应用身份。** `graduation_test_app` 仅映射 `Graduation_Test`，5 个获授权的认证过程均实际执行成功。直接读取 8 张基表均返回 SQL `229`，建表返回 SQL `262`。
- **只读查库身份。** `graduation_test_demo_reader` 仅映射 `Graduation_Test`。查询 `dbo.Role` 和 `dbo.Permission` 分别返回 3、26 行。直接读取 `dbo.Account` 和 `UPDATE dbo.Role` 均返回 SQL `229`。
- **跨库检查。** `Graduation_Dev`、`Graduation_Demo` 均无上述两个身份的同名或同 SID 映射，本次迁移和验权未向两库写入数据。三库用途与允许操作沿用上文。
- **开发预检与 TLS。** 据提供的预检结果，`Microsoft.Data.SqlClient` `8.0.0` 使用 `Encrypt=Mandatory;TrustServerCertificate=False`，通过 `ServerCertificate` 精确固定 SQL 端点的公开叶证书，对 `Graduation_Test` 的最小只读预检成功。首次建立信任以已复核 TDS 证书指纹的 SQL 端点公开叶证书为依据。本次预检的信任范围限于该叶证书，系统共享 CA 的信任范围另行核对。[Microsoft SqlClient 加密与证书校验](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation?view=sql-server-ver16) · [SqlClient 8.0.0](https://www.nuget.org/packages/Microsoft.Data.SqlClient/8.0.0)
- **接入验收交接。** 已复核指纹的单进程连接和证书固定预检属于用户批准的临时开发信任。[#04](04-remote-smoke.md) 在 [#03](03-first-session.md) 完成后，从应用宿主机独立验证公开叶证书精确固定和目标数据库身份。常规主机名和 CA 信任链是另一条验收路径。

### 2026-12-15 · 首次探测与本机 SQL Server 核对

- **首次探测。** Windows 宿主机用 `TcpClient` 连接 1344 成功。直接发起 TDS 8.0 TLS 握手时，对端在返回证书前关闭连接。TDS 7.x PRELOGIN 返回 `ENCRYPT_ON (0x01)` 并通告 `16.0.4335.0`，随后 Windows `SslStream` 校验返回 `RemoteCertificateNameMismatch` 和 `RemoteCertificateChainErrors`。首次探测止于登录前。[TDS PRELOGIN 协议](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-tds/60f56408-0188-4cd5-8b90-25c6f2423868)
- **首次证书对照。** SQL 端点证书的 Subject 和 Issuer 均为 `CN=SSL_Self_Signed_Fallback`，提供的公开叶证书为 `CN=l.kpoier.com`、由 Let's Encrypt 签发，两者精确比对失败。采用常规 CA 验证时，SQL 端点需配置覆盖 `l.kpoier.com` 且应用宿主机可验证的证书链。[Microsoft SqlClient 加密与证书校验](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation?view=sql-server-ver16)
- **官方客户端。** 设计选用的驱动为 NuGet.org 的 `Microsoft.Data.SqlClient`。确定与 `net10.0` 兼容的受支持稳定版后，在 `Graduation.Infrastructure` 项目目录用 `dotnet package add Microsoft.Data.SqlClient --version <版本>` 固定依赖。已核对官方包与命令，未在本票改动项目依赖或验证还原。[NuGet 官方包](https://www.nuget.org/packages/Microsoft.Data.SqlClient) · [.NET 10 CLI](https://learn.microsoft.com/dotnet/core/tools/dotnet-add-package)
- **曾核验的本机备选。** 当时的 .NET SDK 为 `10.0.401`，进程非管理员，PATH 未找到 `SqlLocalDB`、`docker`、`sqlcmd`，常规 SQL Server 安装目录、LocalDB 安装注册表项及 WSL 发行版均未发现。微软签名的 SQL Server 2022 LocalDB 独立 MSI（`16.0.1000.6`）确认设置 `ALLUSERS=1`。如将来选本机方案，可由管理员预装，随后普通账户用 `SqlLocalDB.exe create GraduationLocal 16.0 -s` 启动私有实例。本机未安装或实连 LocalDB。[LocalDB 安装](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb?view=sql-server-ver16) · [SqlLocalDB 命令](https://learn.microsoft.com/en-us/sql/tools/sqllocaldb-utility?view=sql-server-ver16) · [MSI 安装范围](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context)
