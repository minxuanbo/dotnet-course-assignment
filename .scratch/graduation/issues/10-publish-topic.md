# 10: 教师发布自己的课题

**What to build:** 教师选定批次，填写题名、简介、要求、名额和面向专业，提交后能查到自己主导的新题。

**Blocked by:** [#08 设置学年、志愿数和两个时间窗](08-batch-windows.md)

**Status:** done

**范围**　基础交付 · 发布与报名 · 第 14 周  
**需求**　B2 · R2 · R8 · T3 · P08 · K05  
**验证**　V07 · U09  
**关联**　[用户故事 10](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为教师，我希望发布写明研究方向和条件的课题，以便让学生看到招生要求。

## 验收条件

- [x] 五项分别缺失、空白文本、空专业集合、零或非整数名额均被拒，输入保留并定位错误。
- [x] 一次提交写入课题和至少一个有效专业，发布人成为唯一主指导。忽略伪造的主指导编号，批次或专业无效时不留下残缺课题。
- [x] 无教师身份资料或发布权限的账号被拒。成功后展示主指导、正整数名额和零报名初值。

## 对照原设计验证

- **V07**　逐一缺填五项以及传入 0、负数、小数名额均失败。有效提交后只有一个主指导且专业关联完整

## 交接

直接依赖这项工作的后续工单有 [#11 按可见范围找题并查看余量](11-topic-discovery.md)、[#17 主指导查找并邀请联合指导教师](17-invite-advisor.md)。

## Comments

### 2026-12-16 · 脚本就绪，交主会话部署

1. 仅在 `Graduation_Test`，确认 #03 的 001–003、Grant-AppPermissions 与 #08 的 020 已完成，快照隔离已开启。SQL Server 2022，兼容级别至少 130。部署者按 `GO` 顺序在同一事务执行 [030-topics.sql](../../../database/030-topics.sql) 的 6 批，仅末批绑定 `@AppLogin nvarchar(128)` 为现有受限应用用户。仅授权执行三个公开过程。
2. 提交后单独执行 [TopicPublicationFixture.sql](../../../tests/Graduation.Tests/Sql/TopicPublicationFixture.sql)，脚本自管事务。部署者使用本机 Test 配置的 T01 测试口令，分别调用四次 #03 的 `AccountPasswords.Hash` 或等价 Identity 哈希器，独立随机盐。按 `fixture10-` 后缀 lead、other、no-profile、no-permission 依次绑定 `@FixtureHashLead`、`@FixtureHashOther`、`@FixtureHashNoProfile`、`@FixtureHashNoPermission`，均为 `nvarchar(512)`。禁止复制已有散列或输出秘密。独立 2210 学年、两个专业、一个角色和四个账号，不改种子。重跑 HTTP 不必重跑 fixture。
3. 使用受限配置执行 `dotnet run --project tests/Graduation.Tests -c Release -- --topic-sql $appPath`。每轮标记独立。请主会话按标记核对只有两条课题、专业分别为两项和一项，无失败残留。

### 2026-12-16 · 受限联调

- 主会话反馈 030 六批已整体提交，核实三个对象级 EXECUTE。fixture 独立事务 PASS，4 个账号、4 个不同散列、3 份教师资料、3 份发布权限，未遗留开放事务。
- 首轮 `--topic-sql` 通过。主会话只读回查 `fixture10-3b551c75278048339009503e853c1220`，共 2 题。`-lead` 和 `-other` 与各自主指导各匹配 1 条，分别关联 2 和 1 个不同专业，`-invalid` 为 0。
- Windows，.NET SDK 10.0.401。执行 `git.exe merge --no-edit codex/graduation-integration` 时已包含 `d2d7c9d`。`dotnet build Graduation.sln -c Release` 为 0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build` 的 7 项和追加 `-- --roles-http` 的匿名回归均通过。匿名确认页从 404 修复为 302 登录跳转，匿名 POST 为 401。
- 按上方步骤 3 复跑 HTTPS 验收通过，标记 `fixture10-a8c17597f2ec4c1491d99891841c7dff`。五项及批次分别缺失、空白与超长文本、空专业、无效批次及专业、名额为零、负数、小数、溢出或非数字均返回 400，字段提示和有效输入保留。缺防伪令牌返回 400。缺教师资料的提交最初未通过断言，接入写过程后，该账号及缺权限账号的 GET、POST 均为 403。
- 两位教师并行有效提交分别返回 303，按独立地址回读题名、学年、简介、要求、各自主指导、名额 2、完整去重专业与发布时已报名 0 人。伪造 LeadId 无效，同轮无效专业返回 400，其他教师读取确认页返回 403。确认页 `/topics/{id}/publication` 只展示发布初值，实时人数交 #11。仅复用受限配置，未执行 DDL 或修改原种子。
- `node.exe --check src/Graduation.Web/wwwroot/js/topics.js` 通过。Edge 159.0.4402.55 无头模式加载 HTTPS 错误响应中去令牌的本地表单及实际 CSS、JS，在 1336 和 530 px 视口复测。原先失焦、改正和首次错误聚焦失败，补入脚本后六项标签与必填星号、失焦提示、随输入更新、错误定位、名额及多选保留、无横向溢出均通过。浏览器检查限该表单，登录及数据库提交由 HTTPS 测试覆盖。
