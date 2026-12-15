# 04: 验证应用接入既有数据库

**What to build:** 通过经授权的连接验证 l.kpoier.com:1344，形成可复用的脱敏接入记录。

**Blocked by:** [#02 确认现有 SQL Server 的接入范围](02-db-access.md)、[#03 用三类种子账号登录并安全登出](03-first-session.md)

**Status:** done

**范围**　基础交付 · 环境与登录 · 第 13 周  
**需求**　T1 · T2 · T4 · 交付 D3  
**验证**　N04  
**关联**　[用户故事 04](../spec.md#user-stories) · [设计 §5、§6、§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为部署人员，我希望从应用所在机器验证既有 SQL Server 连接，以便在业务接入前发现证书、权限或库名问题。

## 验收条件

- [x] 将主机和端口映射为 SQL Server 的 tcp:l.kpoier.com,1344。通过本机秘密配置传入库名和凭据，验证服务器证书与目标身份，保留非默认端口。
- [x] 在批准的目标执行最小只读连通性检查，记录实际引擎、数据库、连接加密和可用权限。若引擎或版本与设计不符，记录差异和后续处理，不直接修改实例。
- [x] 仅当另有明确授权的空开发库可用，才在该库验证种子账号登录。对现有业务数据保持只读，区分连接通过与登录通过两种结果。
- [x] 配置缺失或凭据错误时，只给排障提示。交付不含秘密的配置说明与检查结果，不新增公开诊断接口。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 应用宿主机最小只读冒烟

- **环境与复跑。** 当前 Windows 应用宿主机（构建 `26300`），.NET SDK `10.0.401`、.NET 运行时 `10.0.12`。维护入口复用应用的连接配置校验与 `Microsoft.Data.SqlClient 8.0.0`。在仓库根目录执行 `dotnet run --file tools/Test-RemoteSql.cs -- "<本机只读配置路径>"`。本机 ACL 保护的 `graduation-test-demo-reader.json` 通过 `ConnectionString` 提供 `tcp:l.kpoier.com,1344`、`Graduation_Test`、只读 SQL 凭据和本机公开叶证书的绝对路径。连接使用 `Encrypt=Mandatory;TrustServerCertificate=False;ServerCertificate=<本机叶证书文件>`。凭据经维护进程读取，不作为命令行参数。[私有维护入口](../../../tools/Test-RemoteSql.cs) · [SqlClient v8.0.0 连接属性](https://raw.githubusercontent.com/dotnet/SqlClient/v8.0.0/doc/snippets/Microsoft.Data.SqlClient/SqlConnectionStringBuilder.xml)
- **引擎与只读身份。** 实测 SQL Server 2022 Developer Edition（64-bit），Linux，版本 `16.0.4335.5`。当前数据库为 `Graduation_Test`，原始登录与数据库用户均匹配配置的只读身份。两条计数查询结果为 `dbo.Role` 3 行、`dbo.Permission` 26 行。权限元数据确认两表只有 SELECT，有效权限中无 `dbo.Account` SELECT、建表、数据库级 EXECUTE，且不属于数据库所有者、写入者或 DDL 管理角色。本轮只执行 SELECT 和权限元数据查询。
- **证书和加密。** 本机固定文件的 SHA-256 与 #03 经批准的自签叶证书一致。精确固定时，Mandatory 连接成功并完成查询。保留相同目标和强制加密，取消固定后，常规 CA 校验以 `-2146893019` 拒绝连接。换成另一张有效的证书文件后，以 `-2146762480` 拒绝连接。#02 已记录常规校验同时存在主机名不匹配和信任链错误。当前宿主机仅验证通过精确固定的开发路径。只读身份查询本会话的 `sys.dm_exec_connections.encrypt_option` 返回 SQL `300`，未取得服务器端字段。加密结论来自 SqlClient 强制加密下的成功查询及上述证书对照，期间未授予服务器级权限或变更系统信任库。[SqlClient 加密与证书校验](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation?view=sql-server-ver16) · [连接 DMV 权限](https://learn.microsoft.com/en-us/sql/relational-databases/system-dynamic-management-objects/sys-dm-exec-connections-transact-sql?view=sql-server-ver16#permissions)
- **登录范围。** 此次通过的是 SQL 连接和数据库身份检查。按本轮授权只访问 `Graduation_Test`，未验证种子账号的 Web 登录，也未在开发、演示库种入账号。隔离测试库的三类 Web 登录证据见 [#03](03-first-session.md)。
- **失败路径。** 不存在的配置路径返回退出码 `2` 和配置排查提示。通过标准输入送入本地替换的随机错误口令，返回退出码 `3` 和凭据、数据库映射排查提示。两次逐字比对输出均通过，输出中只有固定提示。维护入口直接从终端执行，应用无新增诊断路由。
