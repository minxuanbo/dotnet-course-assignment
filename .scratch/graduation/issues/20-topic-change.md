# 20: 主指导在无人录取时编辑或撤回课题

**What to build:** 主指导校验名额及专业后可改题，确认撤回时自动关闭尚未处理的报名和邀请。

**Blocked by:** [#15 原子完成录取、失效联动和满额限制](15-approve-once.md)、[#18 被邀教师接受或拒绝并更新参与范围](18-reply-invite.md)

**Status:** ready-for-agent

**范围**　基础交付 · 联合指导与结果 · 第 15 周  
**需求**　B3 · R2 · R7 · R8 · R9 · P08 · K04  
**验证**　V08 · X08 · X11 · U09 · U11  
**关联**　[用户故事 20](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为主指导，我希望在无人被录取时修改或撤回自己发布的题目，以便让变更留痕且不损害已录取学生。

## 验收条件

- [ ] 仅当前通过人数为 0 且课题已发布时可编辑或撤回。不可更换批次和主指导。联指、无关教师、旧版本及已有录取时被拒。
- [ ] 撤回须理由并记录人和时间。同一事务将待审置为失效并注明“课题已撤回”，取消待响应邀请，保留历史结果和已接受关系。
- [ ] 撤回后历史可追溯，题目只读，不再开放报名、审核或接受邀请。并发修改与审核由 #23 复测。

## 对照原设计验证

- **V08**　主指导在无人录取时编辑并撤回，查到人、时间、原因和待审失效结果。有录取时或联指尝试均拒绝
- **X08**　每次响应只成功一次。未接受者无权。撤回后待响应变已取消。每个课题始终有且仅有一位主指导
- **X11**　前两组至多一个动作生效。改额先完成时后续按新额判断，通过先完成则不允许再改额。无撤回课题保留当前录取

## 交接

直接依赖这项工作的后续工单有 [#23 复现双审、抢位和联动失败](23-transaction-races.md)、[#24 核验权限边界和旧会话失效](24-access-checks.md)、[#26 在两款浏览器复核全部页面](26-ui-verification.md)。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 075 就绪，请主会话部署

仅 Graduation_Test，065 后执行。先取本树 [040](../../../database/040-topic-discovery.sql) 中单独的 CREATE OR ALTER PROCEDURE dbo.TopicDiscovery 批次（详情末尾追加主指导 RV 和教师可见的撤题留痕，无参数，无需执行其他批次）。再将 [075](../../../database/075-topic-change.sql) 按 GO 拆为四批，同一事务顺序执行 LeadTopic、TopicEditOptions、ChangeTopic 和授权。只在最后一批绑定 @AppLogin nvarchar(128) 为 #03 受限应用数据库用户，仅授予两个过程 EXECUTE。无需改表或重跑种子。部署前 Release 测试 --change-sql 得到 SQL 2812。

查询参数 @UserId bigint、@SessionVersion int、@TopicId bigint。写过程另传 @Version varbinary(max)（必须 8 字节）、@Withdraw bit（0 编辑，1 撤题），编辑用 @Title、@Summary、@Requirements、@MajorIds（JSON 数组）各 nvarchar(max) 和 @Quota int，撤题用 @Reason nvarchar(max)。独立夹具随后追加。

### 2026-12-16 · #20 独立夹具就绪，请主会话部署

040 文件摘要前缀 85CC09EBAB0C，075 为 40DCC1AA3F2A。075 后仅在 Graduation_Test 单独执行一次 [TopicChangeFixture.sql](../../../tests/Graduation.Tests/Sql/TopicChangeFixture.sql)，单批自带事务，唯一参数 @FixtureHashes nvarchar(max)。按 #15 方式用同一受限配置 T01 测试口令生成 **6** 个独立随机盐 Identity 哈希的 JSON 数组。仅新增 fixture20-0 至 5、2220 学年及配套数据，主用例每轮通过 HTTPS 新建独立题。

### 2026-12-16 · SQL 已释放，可安排 #25

#20 受限 HTTPS 联调已通过，进程及数据库连接已关闭。编辑、已有录取拒绝、全部退出后编辑、撤回留痕、待审失效、#18 已取消邀请的接受和拒绝重放已验证。无后续 SQL 需求。#23 并发复测另排。
