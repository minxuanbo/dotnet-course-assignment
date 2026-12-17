# 05: 完成首次改密和本人改密

> 此处保留原工单及当时的验收记录。当前正式密码规则为 8 至 128 个字符，演示库首次登录流程见 [README](../../../README.md#默认账号)。

**What to build:** 用户通过个人账号页改密，获发临时密码的用户首次登录只能改密或登出。

**Blocked by:** [#03 用三类种子账号登录并安全登出](03-first-session.md)

**Status:** done

**范围**　基础交付 · 用户与批次 · 第 13 周  
**需求**　A1 · T2 · P01  
**验证**　V01 · N04 · U09  
**关联**　[用户故事 05](../spec.md#user-stories) · [设计 §5、§6、§8](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为账号持有人，我希望验证旧密码并设置新密码，以便让被替换的口令和旧设备会话一起失效。

## 验收条件

- [x] 核对旧密码和两次新密码，校验长度 10–128 字符。错误时不回填任何密码，原凭据仍有效。
- [x] 改密后清除首次改密标记，提升安全版本。旧密码和所有旧会话失效，新密码可重新登录。
- [x] 以两个客户端验证跨会话失效。相同测试密码对应的哈希不同，日志与配置查不到明文。

## 对照原设计验证

- **V01**　三个角色分别登录、刷新、改密和登出。旧密码失败，新密码成功，过期会话不能继续使用

## 交接

直接依赖这项工作的后续工单有 [#06 管理用户、停用账号和重置密码](06-manage-users.md)。

## Comments

### 2026-12-16 · 实现及验收

- Windows、.NET SDK 10.0.401、Release 构建，0 个警告、0 个错误。使用既有 `AuthGetOwnPassword`、`AuthChangeOwnPassword` 和会话校验过程，无数据库迁移。服务端校验旧密码、两次新密码及长度，拒绝沿用旧密码。写入依据当前用户与票据的安全版本，成功后要求重新登录。
- `dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过 5 项本地 HTTP 检查。`--sql <本机应用秘密文件路径>` 在 S05 首次改密测试前通过 #03 的三角色登录、刷新、授权、登出、旧票据、首次改密门禁、空闲超时与限流用例。
- `--password-sql <本机应用秘密文件路径>` 在真实 Graduation_Test 验证 S04 本人改密。`--first-password-sql <同一文件路径>` 验证 S05 首次改密，首次登录跳转改密页，新密码登录后可进工作区。两项均先后验证拒绝 9 / 129 字符、接受 10 / 128 字符、拒绝旧密码错误、确认输入不一致、沿用旧密码以及缺防伪令牌。错误表单清空密码，现有会话仍有效。
- S04 与 S05 均通过双客户端测试。改密方 Cookie 清除，提交方旧票据重放和另一客户端均回到登录页，旧口令返回 401，新口令登录成功。测试结束通过本人改密恢复各自的种子口令，并核对相同口令的新旧散列不同。额外使用两个合成账号验证相同口令生成各自有效的不同散列。运行时采集日志和应用配置检查均未发现本次表单口令。
- Edge 使用合成表单值运行改密脚本，确认失焦提示、后续输入即时更新、重新校验确认密码及提交定位首错。真实 HTTPS 输出另验含服务端生成的长度、确认密码属性和脚本引用。
- V01 三类身份的登录、刷新、登出及空闲过期由 #03 的真实 SQL 测试覆盖。本票只更改 S04 和 S05 的口令。管理员和教师的改密留到全角色端到端验收。
- S05 通过本人改密恢复原口令后，安全版本为 11。授权部署代理在 `Graduation_Test` 按版本恢复 `MustChangePassword=1` 并将版本递增到 12，保留口令散列和本机秘密文件。
- 合入集成提交 `8476c9c` 后，Release 构建为 0 警告、0 错误。使用原本机配置复跑 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --sql <本机应用秘密文件路径>`，全部通过。S05 原口令登录后仍只能改密或登出，登出后旧票据重放被拒绝。本轮未重跑 `--first-password-sql`。

### S05 真实 SQL 首次改密夹具

S05 是 #03 复跑用的首次改密账号。用受限应用账号在 `Graduation_Test` 先核对 S05 仍启用、原口令可验证且 `MustChangePassword=1`。符合条件时可直接开始，不需要预写数据。首次改密验收命令为 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --first-password-sql <原本机应用秘密文件路径>`。测试用本人改密入口恢复种子口令，通过散列核对恢复结果，并输出恢复后的安全版本。须先由主会话安排部署代理接手恢复，再运行此入口。

恢复由授权部署代理在 TEST 中执行，`@ExpectedVersion` 绑定为测试验证原口令后的版本。使用同一个事务级应用锁，与应用写入串行。守卫或预期行数校验失败时，停止并复核当前夹具。成功后用原文件运行 #03 的 `--sql`，S05 必须重新进入首次改密页或登出。

```sql
-- @ExpectedVersion int is bound by the local deployment runner.
IF DB_NAME() <> N'Graduation_Test' THROW 51000, 'TEST fixture only.', 1;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @LockResult int;
EXEC @LockResult = sys.sp_getapplock
    @Resource = 'Graduation.Write.v1', @LockMode = 'Exclusive',
    @LockOwner = 'Transaction', @DbPrincipal = 'public', @LockTimeout = 3000;
IF @LockResult < 0 THROW 51001, 'Graduation write lock unavailable.', 1;

UPDATE dbo.Account
SET MustChangePassword = 1, SessionVersion = SessionVersion + 1
WHERE Login = N'S05' AND Enabled = 1 AND MustChangePassword = 0
  AND SessionVersion = @ExpectedVersion;
IF @@ROWCOUNT <> 1 THROW 51002, 'S05 fixture state changed.', 1;
COMMIT TRANSACTION;
```

如果用户路径恢复失败，先由授权部署代理核对 S05 当前安全版本。仅确认原口令已失效时，在同一条受保护的 `UPDATE` 中额外设置 `PasswordHash = @OriginalHash`。该参数由本地部署进程读取原应用秘密文件中的 S05 口令，在内存中调用 `AccountPasswords.Hash` 生成后绑定为 `nvarchar(512)`。应用秘密文件原样保留，执行日志只记录成功与否及新版本。此操作为验收夹具恢复，无产品数据库迁移。
