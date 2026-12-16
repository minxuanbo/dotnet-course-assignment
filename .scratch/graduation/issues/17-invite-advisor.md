# 17: 主指导查找并邀请联合指导教师

**What to build:** 主指导从已发布课题检索合格教师，发出邀请并跟踪待响应状态。

**Blocked by:** [#10 教师发布自己的课题](10-publish-topic.md)

**Status:** done

**范围**　基础交付 · 联合指导与结果 · 第 15 周  
**需求**　F1 · R8 · R9 · P12  
**验证**　V18 · X08 · U06 · U10  
**关联**　[用户故事 17](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为主指导，我希望通过工号或姓名邀请同事，以便让对方自行决定是否共同指导。

## 验收条件

- [x] 搜索前校验主指导关系，候选人只显示必要的姓名与工号，过滤不具响应资格的账号。
- [x] 同题同人只能有一条待响应或已接受的邀请。自邀、重复和越权发起均被拒，记录发送人和时间。
- [x] 待响应人尚无课题管理权，重复发送并发请求只能产生一次有效邀请。

## 对照原设计验证

- **V18**　按工号和姓名各查一次并发邀请，拒绝自邀、重复、非主指导操作。待响应者还不能管理课题
- **X08**　每次响应只成功一次。未接受者无权。撤回后待响应变已取消。每个课题始终有且仅有一位主指导

## 交接

直接依赖这项工作的后续工单有 [#18 被邀教师接受或拒绝并更新参与范围](18-reply-invite.md)。

## Comments

### 2026-12-16 · #11 依赖可用，交主会话部署

仅 `Graduation_Test`，#03、#08、#10 的 030 及快照隔离就绪后，由部署者执行 [035-invitations.sql](../../../database/035-invitations.sql)。第一批仅建表及两个索引，无参数，可先单独部署供 #11 使用。表字段、四种状态和约束见设计 §6，联指关系只取 `State = 'Accepted'`。后续完整脚本可重跑，过程及夹具准备中。个人工作树不执行 DDL。

### 2026-12-16 · 完整脚本和夹具就绪，请主会话部署

1. 仅 `Graduation_Test`，部署者将 [035-invitations.sql](../../../database/035-invitations.sql) 按 GO 拆为 6 批，同一事务依次执行。首批已部署也可重跑。仅末批绑定 `@AppLogin nvarchar(128)` 为 #03 现有受限应用用户。只授予 `dbo.InvitationList` 和 `dbo.SendInvitation` 的 EXECUTE。
2. 提交后单独执行一次 [InvitationFixture.sql](../../../tests/Graduation.Tests/Sql/InvitationFixture.sql)，夹具自管事务。使用本机 Test 配置 T01 口令分别调用 5 次 #03 的 AccountPasswords.Hash 或等价 Identity 哈希器，独立随机盐。依次绑定 `@FixtureHashLead`、`@FixtureHashPeer`、`@FixtureHashDisabled`、`@FixtureHashNoProfile`、`@FixtureHashNoPermission`，均为 nvarchar(512)。新建 2217 学年、独立专业、角色和 5 个账号，不改原种子。重复验收无需重跑夹具。
3. 个人分支使用 `dotnet run --project tests/Graduation.Tests -c Release -- --invite-sql $appPath`。每轮用独立题名标记，部署前首次 HTTPS 在独立账号登录处返回 401。

### 2026-12-16 · 受限验收与交接

- 部署会话确认 `Graduation_Test` 的 035 六批与独立夹具分别提交，两项 EXECUTE、两个函数、2217 学年及五个独立盐的账号复查通过。个人分支只通过受限应用配置运行 HTTPS 验收，未执行 DDL、改原种子或读取基表。
- Windows、.NET SDK 10.0.401。专用工作树初始干净，`git.exe merge --no-edit codex/graduation-integration` 已含 `e28833a`。`dotnet build Graduation.sln -c Release` 为 0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build` 的 8 项及追加 `-- --roles-http` 均通过。邀请端点从匿名 404 修正为 GET 跳转登录、POST 401。
- 同一命令追加 `-- --invite-sql $appPath` 通过，标记 `fixture17-d111d9b345f54656be3ceb389d4e3741`。两位教师各自发布独立课题，从发布成功页进入 P12。按工号与姓名均找到乙，姓名检索仅 1 人，排除本人、停用、无教师资料及无响应权限者，百分号按字面处理。自邀及不存在的教师返回 409，无有效防伪令牌 400，失败后无邀请。缺发送权限的教师读写均 403。
- 两份主指导会话同时提交相同邀请，返回 303 和 409，回读进度仅 1 条待响应，显示乙的姓名、工号和北京时间，候选再查为 0。重发 409 且可刷新本题进度。待响应教师访问该题候选、进度、发布确认及提交邀请均 403。表单额外传入另一题 id 曾覆盖路径并在本人的另一题发出邀请（仅失败轮 `fixture17-dfbb2517e16a44809af3844d24a6d0f9-peer`），将 id 限定为路由绑定后返回 403，最终轮另一题保持空进度。所有轮次按标记隔离，未清理他人数据。
- `dbo.SendInvitation` 取得统一事务锁后按会话和主指导关系复核，发送人取当前账号，时间取数据库 UTC。表约束和唯一筛选索引覆盖 Waiting 与 Accepted。发送人字段依据过程核对，受限账号未直接查表。已接受后禁重邀、拒绝后再邀的实际状态转换交 #18，撤题取消交 #20。待响应人目录、名单范围分别与 #11 和名单功能联验，未将整组 X08 计为通过。
- 追加 `-- --topic-sql $appPath` 复跑 #10 通过，标记 `fixture10-2300184094db46a7b267a7b7cba91430`。`node.exe --check src/Graduation.Web/wwwroot/js/invitations.js` 通过。Edge 159.0.4402.55 无头模式使用去令牌的候选和进度页面样本，加载页面样式与脚本、加入状态区。1336 和 504 px 下各测查询或发送，连点触发从两次降到一次，显示加载或发送提示，模拟 pageshow 后按钮恢复。窄屏文档宽度由 566 降至 504 px，无整页横向溢出。检查了每页 10、20、50 选项，未用多页数据验收翻页。浏览器使用本地样本，真实提交由 HTTPS 测试覆盖。

### 2026-12-16 · 合入集成最新基线后复验

功能提交 `ffd0c79`，个人分支合入集成 `a3e1946` 生成 `cf50238`。测试入口冲突保留 #06、#17 两套参数和匿名用例。复跑 Release 构建 0 警告、0 错误，无参数 9 项、`--roles-http` 及 `--invite-sql` 全通过。最终轮 `fixture17-ab567c0194c14bb49a0337935ccf949c` 双会话 303 + 409，回读仅一条待响应，跨题读写拒绝，重发冲突附本题刷新链接。
