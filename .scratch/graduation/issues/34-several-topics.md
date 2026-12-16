# 34: 同一教师同时主导多个课题

**What to build:** 验证主指导可连续发布两题，按题查看相互独立的报名和名额。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S2 · R2 · R9 · P06 · P08  
**验证**　按下列验收条件留证  
**关联**　[用户故事 34](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为教师，我希望在同一批次发布多个不同课题，以便分别管理不同研究方向。

## 验收条件

- [x] 同一教师在同一学年发布两题均成功，各有且仅有一个主指导。
- [x] 一题录取或撤回不改变另一题的容量与记录。已有一对多关系满足时复用现有实现并保留验证。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · S2 同一教师分别管理两题

- 前置 #28 已完成。由 `d75b37c` 快进至 `1cde232`，回归测试提交 `6e724df`，再合入集成 `189508c` 得到 `5616ca7`。仅补测试与证据，未改业务代码或数据库脚本。
- [030](../../../database/030-topics.sql) 把发布人写入单个非空教师外键 `LeadId`，该列索引不唯一。[040](../../../database/040-topic-discovery.sql) 按 `TopicId` 聚合人数，[060](../../../database/060-roster-reject.sql) 按题读取名单。[065](../../../database/065-review-approve.sql) 录取后只联动该生其他待审志愿，[075](../../../database/075-topic-change.sql) 撤题只关闭本题待审报名和待响应邀请。
- 本次收尾在 Windows、.NET SDK 10.0.401 执行 `dotnet build Graduation.sln -c Release --no-restore`，0 警告、0 错误；`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认 22 项、追加 `-- --menu-http` 3 项、`-- --roles-http` 1 项均通过。`--several-topics-sql` 用无服务器地址的非 TEST 配置离线验证，在启动 HTTPS 前被拒绝；本次未连接 SQL。
- [专项 HTTPS 回归](../../../tests/Graduation.Tests/SeveralTopicsHttpTests.cs) 由 db agent 在 `Graduation_Test` 执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --several-topics-sql <本机测试配置>`。复用 #20 的 2220 学年、改题专业甲和教师 fixture20-0。每轮使用独立前缀 `fixture20-S34-` 新建两题和两名学生，避免跨批次录取历史影响复测。学生 A 报甲，学生 B 同报甲乙，分别检查甲录取 A 后乙的待审记录、乙撤题后甲的录取与待审记录。保留测试记录。
