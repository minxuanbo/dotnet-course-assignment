# 22: 教师按主指导和联指身份查学生

**What to build:** 教师在“我指导的学生”按学年、课题、身份及学生检索，分清每一行的本人职责。

**Blocked by:** [#16 指导教师办理退出并释放一个名额](16-record-exit.md)、[#18 被邀教师接受或拒绝并更新参与范围](18-reply-invite.md)

**Status:** done

**范围**　基础交付 · 联合指导与结果 · 第 15 周  
**需求**　G2 · R8 · R9 · P14  
**验证**　V22 · X09 · U06 · U10 · U12  
**关联**　[用户故事 22](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为教师，我希望按自己在各课题中的身份查看已录取学生，以便掌握当前实际指导名单。

## 验收条件

- [x] T02 同时主导丙并联合指导甲，两题学生各一行，身份标记正确，多专业不会重复计入。
- [x] 只显示当前通过的学生。已退出、待审核、未接受邀请或无关课题记录不出现在数据、分页和总数中。
- [x] 按姓名和学号检索能复现结果。办理退出后刷新，学生从相应名单消失。

## 对照原设计验证

- **V22**　同一教师在不同课题分别任主指导和联指，核对身份标记和当前已通过学生，排除已退出者及无关课题
- **X09**　受保护对象统一 403，无学生信息，无越权写入。列表、分页总数、筛选选项和指导结果无甲的数据

## 交接

直接依赖这项工作的后续工单有 [#24 核验权限边界和旧会话失效](24-access-checks.md)、[#26 在两款浏览器复核全部页面](26-ui-verification.md)。

## Comments

### 2026-12-16 · 085 就绪，请主会话协调部署

仅 Graduation_Test，070 后由主会话将 [085-advisees.sql](../../../database/085-advisees.sql) 按 GO 分两批，在同一事务顺序执行。首批创建或更新 dbo.MyAdvisees，无部署参数。第二批绑定 @AppLogin nvarchar(128) 为 #03 现有受限应用数据库用户，仅授该过程 EXECUTE。运行参数依次为 @UserId bigint、@SessionVersion int、@Year smallint、@TopicId bigint、@IsLead bit、@Q nvarchar(120)、@Offset bigint、@PageSize int。复用 040 TopicScope，独立夹具稍后追加。未连接数据库，等待 #25 结束及主会话放行。

### 2026-12-16 · 独立夹具已就绪

085 后仅在 Graduation_Test 由主会话单独执行 [AdviseesFixture.sql](../../../tests/Graduation.Tests/Sql/AdviseesFixture.sql) 一次。单批自带事务，@FixtureHashes nvarchar(max) 为 JSON 数组，按 #16 的方式用受限测试配置对应的夹具口令分别生成 **20 个独立 Identity 哈希**。新增 fixture22-0 至 19、独立角色和 2222、2322、2422 学年，不重跑原种子。2222 学年保留甲丙双身份、未接受邀请、无关课题与待审对照，2322 学年 11 条用于翻页，2422 学年只供退出测试。

### 2026-12-16 · #22 Release 验收

- 起点 eda1209，#16 和 #18 已验收。Windows、.NET SDK 10.0.401。运行 `dotnet build Graduation.sln -c Release`，0 警告、0 错误。运行 `dotnet run -c Release --project tests/Graduation.Tests --no-build` 通过。匿名 GET /me/advisees 首测 404，接入权限后 302 转登录。临时离线 Razor 样本依次验证身份与时间、筛选项、翻页链接由失败到通过，随后移除临时入口。
- #25 释放且数据库代理确认 085、EXECUTE 与独立夹具后，使用本机受限配置运行 `dotnet run -c Release --project tests/Graduation.Tests --no-build -- --advisees-sql $appPath`。真实 HTTPS、Cookie 和 Graduation_Test。仅操作 fixture22 系列，未自行执行 DDL、重跑初始化或修改种子。
- 2222 学年 fixture22-1 对应 T02。甲联合指导、丙主指导各一行，共 2 条。甲面向两个专业。UTC 2020-02-02 17:05 显示为北京时间 2020-02-03 01:05。姓名、学号、课题、联指分别筛得甲 1 条，甲与主指导组合 0 条。2322 学年分页保留筛选，11 条为 10 + 1，无重复。
- 待审、未接受和无关记录未进入结果。未接受、无关课题不在选项，指定对应编号及不存在编号均为 403。无参与教师伪传教师号仍为 0 条且无课题选项，学生无入口且直达 403。非法分页大小返回 400。
- 2422 学年仅对 fixture22-19 通过 #16 表单办理退出，返回 303。刷新同一查询由 1 变 0，退出课题不再出现在选项，全部名单无此人，学生历史仍有已退出及原因。复跑只校验已有退出结果。跨浏览器、分辨率及交互实测留 #26。

### 2026-12-16 · 同步集成及复测

本地实现 bd9f864，个人分支合入集成 5151524 得 ad16867。仅测试入口帮助文字冲突，同时保留 --change-sql 与 --advisees-sql。合并后 Release 构建 0 警告、0 错误，无参 HTTP 17 项及 --advisees-sql 5 组回归通过，退出未重复提交。Node.js 24.21.0 内存事件测试先发现查询按钮未禁用，复用 catalog.js 的提交逻辑后，加载提示、阻止第二次提交和 pageshow 恢复均通过。#22 已结束使用 Graduation_Test。
