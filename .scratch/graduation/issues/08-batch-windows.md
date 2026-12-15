# 08: 设置学年、志愿数和两个时间窗

**What to build:** 管理员可新增唯一学年批次，设置志愿数、报名和审核起止时间，手动开关报名。

**Blocked by:** [#03 用三类种子账号登录并安全登出](03-first-session.md)

**Status:** in-progress

**范围**　基础交付 · 用户与批次 · 第 13 周  
**需求**　B1 · R1 · T3 · P05 · K01 · K06 · K08  
**验证**　V06 · X01 · U06 · U09 · U12  
**关联**　[用户故事 08](../spec.md#user-stories) · [设计 §5、§6、§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望维护批次及开放时段，以便控制学生报名和教师审核的时间。

## 验收条件

- [ ] 学年不重复，两组起止分别递增。初始关闭，开关只影响报名。以数据库时间判定，界面按北京时间显示，含开始不含结束。
- [ ] 配置志愿数 L 必须为正整数，同时显示实际可报 L−1 份。L 为 1 时提示确认。基线的两窗分别校验，顺序校验归 #37。
- [ ] 用带待审计数的测试场景验证降低 L 的保护规则，真实报名接入后在 #12 复测。未授权请求或过期版本不能改变批次。

## 对照原设计验证

- **V06**　配置学年、报名与审核时间、志愿数。重复学年、倒置时间、非正 L 均拒绝。手动关停后学生提交失败
- **X01**　两窗边界均为拒绝、允许、允许、拒绝。开关关闭时即使在报名期也不能提交。排队至过期的请求拒绝

## 交接

直接依赖这项工作的后续工单有 [#09 给用户授权并验证即时撤权](09-assign-roles.md)、[#10 教师发布自己的课题](10-publish-topic.md)。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

2026-12-16 开发中。P05 使用 GET /batches 及新增、编辑、打开和关闭四个 POST 入口验证，对数据库行为使用 Graduation_Test。部署预告：由主会话按 GO 分批执行本工作树的 database/020-batch-windows.sql，最后一批绑定 nvarchar(128) @AppLogin（#03 已建应用用户），目标 Graduation_Test。待脚本写好并更新本记录后再部署；本会话不执行真库 DDL。

部署脚本和可回滚 fixture 已准备。先完成 #03，确认 Graduation_Test 的 snapshot_isolation_state 为 1；主会话按 GO 分批执行 database/020-batch-windows.sql，末批绑定 @AppLogin。日常 HTTP 验收只需受限账号。主会话可在 #10/#12 建表前，以部署身份在 Graduation_Test 另跑 tests/Graduation.Tests/Sql/BatchWindowsFixture.sql（无参数），同一事务临时建立最小 Topic/Application 表并回滚。该 fixture 验证精确边界及受影响人数，真实报名流程仍由 #12 复测。

SQL HTTP 测试由主会话部署后执行，PowerShell 先将本机 #03 应用秘密文件路径存入 $batchSecretPath，再在本工作树运行：

```powershell
dotnet run --project tests/Graduation.Tests -c Release -- --batch-sql $batchSecretPath
```

测试要求本机信任 ASP.NET HTTPS 开发证书，使用 #03 已完成首次改密的测试账号。测试从 2100–2199 中选未占用学年，通过正常页面操作留下一条关闭报名的测试批次。时间规则另用 SQL fixture 校验。#37 顺序校验留到该票接入。

本地证据（Windows，.NET SDK 10.0.401）：`dotnet run --project tests/Graduation.Tests -c Release` 中，新增匿名入口测试先因 GET /batches 返回 404 失败，实现后返回 302 至 /login，6 项本地 HTTP 测试全部通过。`dotnet build Graduation.sln -c Release --no-restore` 为 0 警告、0 错误；`node --check src/Graduation.Web/wwwroot/js/batches.js` 通过。批次 SQL 脚本及真实库 HTTP 测试、SQL fixture 由主会话部署协调，目前本会话未执行，验收项保留未勾选。真实课题和报名接入后，#12 须以实际待审记录复测降 L 和排队跨截止点。
