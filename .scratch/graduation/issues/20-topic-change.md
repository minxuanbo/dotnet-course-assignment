# 20: 主指导在无人录取时编辑或撤回课题

**What to build:** 主指导校验名额及专业后可改题，确认撤回时自动关闭尚未处理的报名和邀请。

**Blocked by:** [#15 原子完成录取、失效联动和满额限制](15-approve-once.md)、[#18 被邀教师接受或拒绝并更新参与范围](18-reply-invite.md)

**Status:** done

**范围**　基础交付 · 联合指导与结果 · 第 15 周  
**需求**　B3 · R2 · R7 · R8 · R9 · P08 · K04  
**验证**　V08 · X08 · X11 · U09 · U11  
**关联**　[用户故事 20](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为主指导，我希望在无人被录取时修改或撤回自己发布的题目，以便让变更留痕且不损害已录取学生。

## 验收条件

- [x] 仅当前通过人数为 0 且课题已发布时可编辑或撤回。不可更换批次和主指导。联指、无关教师、旧版本及已有录取时被拒。
- [x] 撤回须理由并记录人和时间。同一事务将待审置为失效并注明“课题已撤回”，取消待响应邀请，保留历史结果和已接受关系。
- [x] 撤回后历史可追溯，题目只读，不再开放报名、审核或接受邀请。并发修改与审核由 #23 复测。

## 对照原设计验证

- **V08**　主指导在无人录取时编辑并撤回，查到人、时间、原因和待审失效结果。有录取时或联指尝试均拒绝
- **X08**　每次响应只成功一次。未接受者无权。撤回后待响应变已取消。每个课题始终有且仅有一位主指导
- **X11**　前两组至多一个动作生效。改额先完成时后续按新额判断，通过先完成则不允许再改额。无撤回课题保留当前录取

## 交接

直接依赖这项工作的后续工单有 [#23 复现双审、抢位和联动失败](23-transaction-races.md)、[#24 核验权限边界和旧会话失效](24-access-checks.md)、[#26 在两款浏览器复核全部页面](26-ui-verification.md)。

## Comments

### 2026-12-16 · 075 就绪，请主会话部署

仅 Graduation_Test，065 后执行。先取本树 [040](../../../database/040-topic-discovery.sql) 中单独的 CREATE OR ALTER PROCEDURE dbo.TopicDiscovery 批次（详情末尾追加主指导 RV 和教师可见的撤题留痕，无参数，无需执行其他批次）。再将 [075](../../../database/075-topic-change.sql) 按 GO 拆为四批，同一事务顺序执行 LeadTopic、TopicEditOptions、ChangeTopic 和授权。只在最后一批绑定 @AppLogin nvarchar(128) 为 #03 受限应用数据库用户，仅授予两个过程 EXECUTE。无需改表或重跑种子。部署前 Release 测试 --change-sql 得到 SQL 2812。

查询参数 @UserId bigint、@SessionVersion int、@TopicId bigint。写过程另传 @Version varbinary(max)（必须 8 字节）、@Withdraw bit（0 编辑，1 撤题），编辑用 @Title、@Summary、@Requirements、@MajorIds（JSON 数组）各 nvarchar(max) 和 @Quota int，撤题用 @Reason nvarchar(max)。独立夹具随后追加。

### 2026-12-16 · #20 独立夹具就绪，请主会话部署

040 文件摘要前缀 85CC09EBAB0C，075 为 40DCC1AA3F2A。075 后仅在 Graduation_Test 单独执行一次 [TopicChangeFixture.sql](../../../tests/Graduation.Tests/Sql/TopicChangeFixture.sql)，单批自带事务，唯一参数 @FixtureHashes nvarchar(max)。按 #15 方式用同一受限配置 T01 测试口令生成 **6** 个独立随机盐 Identity 哈希的 JSON 数组。仅新增 fixture20-0 至 5、2220 学年及配套数据，主用例每轮通过 HTTPS 新建独立题。

### 2026-12-16 · SQL 已释放，可安排 #25

#20 受限 HTTPS 联调已通过，进程及数据库连接已关闭。编辑、已有录取拒绝、全部退出后编辑、撤回留痕、待审失效、#18 已取消邀请的接受和拒绝重放已验证。无后续 SQL 需求。#23 并发复测另排。

### 2026-12-16 · 实现与验收

- 专用树 codex/graduation-20 从集成 96e5212 干净起步，功能提交 4cb0968。主会话确认在 Graduation_Test 依次部署 040 的详情查询批、075 四批及独立夹具。受限应用身份仅执行公开过程，本树未执行 DDL，未改原种子。
- Windows、.NET SDK 10.0.401。TDD 按 spec 验证 MVC/HTTPS 和 SQL 公开入口。部署前无效会话得到 SQL 2812，部署后为 51400。匿名编辑 404、保存 405、撤题 404 分别修至跳转登录、401、401。联调先发现缺少编辑入口、撤题提示和撤回留痕，逐项补齐后通过。
- 在合入 #16 前运行 `dotnet run --project tests/Graduation.Tests -c Release -- --change-sql $appPath`，最终标记 fixture20-6d3a229cb9944f44b8b3e1a2de132494，课题 142。复用 #10 发布和五项输入。无效名额、空专业、不存在专业、无效版本均 400，字段错误保留输入。伪造批次、教师和路径编号不改变归属。修改五项成功，编辑及撤回旧版均 409。已有 1/2 录取时同版本两项操作均 409，全部退出后可编辑且历史仍在。联指和待响应教师均不能编辑、撤回，返回 403。
- V08、X08 和 #18 补验。撤题缺确认、空白、501 字原因或缺防伪均 400。主指导撤题成功 303，联指仍可查到主指导、本人、撤题人、方向调整及北京时间 12:03:49.607。教师名单和学生历史均显示“课题已撤回”，学生看不到内部理由。撤回后拒绝报名、审核、修改、重复撤题，均 409。待响应邀请变已取消，使用原表单重放接受、拒绝均 409，处理时间与撤题一致，无参与权。已接受关系保留。075 在统一写锁下同事务完成三项状态更新。受限应用无直接表读取权限，依据 HTTPS 结果和过程核对。12:03:53 释放，无后续 SQL 需求。
- `git.exe merge --no-edit codex/graduation-integration` 合入 eda1209，提交 cb356c7，解决 LoginTests.cs 帮助文本冲突并保留双方入口。合并后 `dotnet build Graduation.sln -c Release` 0 警告、0 错误，`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认 16 项通过。释放后未重跑 SQL。
- U09、U11 使用 Playwright 1.66.0、无头 Edge 159.0.4402.55 在离线页面加载撤题模板片段和实际脚本，拦截所有请求。双身份并列报名表单复现全局 form 重复声明，详情使用模块脚本后通过。空白失焦提示、错误定位、随输入清除、取消保留理由且零提交、确认仅一次 POST 带 confirmed 均通过。全站真浏览器联调留 #26，X11 并发修改与审核复测留 #23。
