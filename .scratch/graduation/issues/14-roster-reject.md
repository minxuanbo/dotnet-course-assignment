# 14: 教师查看本题名单并作出不通过决定

**What to build:** 教师查看本题全部状态的报名和陈述，填写或留空理由后判为不通过，学生端同步显示。

**Blocked by:** [#12 提交个人陈述并查看我的报名](12-apply.md)

**Status:** done

**范围**　基础交付 · 审核与退出 · 第 14 周  
**需求**　C4 · 功能 D2 · R4 · R9 · P10 · P09 · K06 · K07  
**验证**　V14 · V16 · X09 · U06 · U08 · U10  
**关联**　[用户故事 14](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为指导教师，我希望查阅本题学生资料并逐份给出不通过决定，以便让学生清楚知道审核结果。

## 验收条件

- [x] 名单支持搜索、状态筛选和分页，显示学号、姓名、专业、陈述、时间与处理记录。先限制参与范围再计算总数。
- [x] 只允许本题指导教师在审核期内处理已发布课题的待审记录。登记审核人与时间，空理由显示“未填写理由”，不占名额且不改变其他报名。
- [x] 不得通过替换路径课题号或报名号访问其他课题。过期版本冲突时刷新，已满课题仍可处理不通过。

## 对照原设计验证

- **V14**　主指导与已接受联指能查看本题所有状态、学生姓名、学号、专业及陈述，其他教师被拒
- **V16**　分别留空和填写理由。本人能看到对应结果，保留审核人与时间，不占名额且不影响其他题
- **X09**　受保护对象统一 403，无学生信息，无越权写入。列表、分页总数、筛选选项和指导结果无甲的数据

## 交接

直接依赖这项工作的后续工单有 [#15 原子完成录取、失效联动和满额限制](15-approve-once.md)。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 060 名单查询部分就绪

主会话在 Graduation_Test 的 050 后部署 [060-roster-reject.sql](../../../database/060-roster-reject.sql)。第一批 dbo.ApplicationRoster 无部署参数。请等完整脚本与独立夹具就绪后统一部署，末批绑定 @AppLogin nvarchar(128)，不重跑种子。

### 2026-12-16 · 060 完整脚本就绪，请主会话部署

仅 Graduation_Test，050 后即可部署，不依赖 055。将 [060-roster-reject.sql](../../../database/060-roster-reject.sql) 按 GO 分成 4 批，在同一事务顺序执行。前 3 批 dbo.ApplicationRoster、dbo.ReviewTarget、dbo.ReviewReject 不带部署参数。第 4 批绑定 @AppLogin nvarchar(128) 为现有 #03 应用数据库用户，仅授予两个过程 EXECUTE，不对内部函数和表授权。独立测试夹具随后提供，与 060 分开执行。

#15 可在统一写锁内调用 dbo.ReviewTarget(@UserId,@SessionVersion,@TopicId,@ApplicationId,'review.approve')。无行即 403，有行返回 StudentId、State、RV、TopicState、Quota、ReviewStart、ReviewEnd。仍须按设计复核状态、版本、时间和录取条件。

### 2026-12-16 · #14 夹具已就绪，请主会话一并部署

060 SHA256 前缀 4824FB1DF44F。其后在 Graduation_Test 单独执行 [RosterFixture.sql](../../../tests/Graduation.Tests/Sql/RosterFixture.sql) 一次，单批自带事务。唯一参数 @FixtureHashes nvarchar(max)，沿用 #12 的 JSON 数组做法，用同一受限测试配置的 T01 测试口令生成 **15** 个独立随机盐 Identity 哈希。仅新增 fixture14-0 至 14、2214 和 2314 学年及其配套独立记录，不重跑原种子。

### 2026-12-16 · #14 实现、联调与交接

- 初始专用工作树干净，与集成同在 `9b50606`。实现 `e889858`，执行 `git.exe merge --no-edit codex/graduation-integration` 合入 `53396fc`，合并提交 `4c51ddd`。保留 #13 撤回和 #14 拒绝入口，两者复用 Changed 冲突状态。仅个人分支本地提交。
- 主会话确认 060 四批及独立夹具一次部署成功，内部函数未直接授权。本票仅使用受限应用配置和 Graduation_Test 的 fixture14 数据，未执行 DDL、未重复初始化、未修改种子。
- Windows，.NET SDK 10.0.401。合并后 `dotnet build Graduation.sln -c Release` 0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认 15 项通过，追加 `-- --roster-sql $appPath` 通过，最终标记 `fixture14-967760b8c3274d32b1a129dd1f64597d`。每轮通过现有过程新增两个独立题目和两份报名，保留结果供核对。
- TDD 记录。部署前过程缺失 SQL 2812，部署后两个过程对无效会话均抛 51600。匿名名单 405、审核 404 分别转为登录跳转和 401。详情链接与翻页测试先失败。跨 MVC 动作生成 URL 时未带 topicId，导致满额行表单地址为空，成功后 303 也缺 Location。两处改为显式传入路径课题号，复验表单、版本、重定向及筛选。失败轮 `fixture14-4a43bf351b3c4946bbfe9a03145e93b1` 在跳转前已提交，单独回读确认甲已拒绝、乙仍待审，未重放或清理。
- V14、U06、U08。主指导与已接受联指均看到本题 11 份六态报名、学号、姓名、专业、陈述、北京时间、审核与退出办理记录。失效原因可见，无录取题名或陈述。按专业每页 10 条，第二页 1 条，按姓名和状态查 1 条，按学号及不匹配状态显示清空入口。状态列表固定为六种业务状态，不从其他课题取值。
- X09 本票范围及 #18 补验。第三人、学生、未知题号读取 403，无陈述和总数。待响应教师持真实编号、版本及本人令牌查名单与提交均 403，同一会话通过 #18 接受后可查可审甲，仍不能访问乙。即使两题主指导相同，替换路径或报名号仍为 403。错误版本、重复拒绝、审核期已结束返回 409，错误页有刷新入口。缺防伪令牌或 501 字理由返回 400。
- V16。联指填写理由，主指导留空，学生回读对应理由或“未填写理由”，教师回读审核人和时间，首份办理后仍余 1 席，另一份仍待审。已满课题显示审核表单，实际调用 ReviewReject 成功后在外层事务回滚，保留可复测样本。
- U10。复用 catalog.js 正在加载提示，`node.exe --check src/Graduation.Web/wwwroot/js/catalog.js` 通过。Node 模拟 DOM 验证首次提交禁用、重复提交拦截和 pageshow 恢复。未做真浏览器验收。已撤回课题在 SQL 复核 Published，实际撤题联动待 #20，跨页指导结果待 #22 和 #24 核对。
- #15 复用 [RosterController.ReviewAsync](../../../src/Graduation.Web/Controllers/RosterController.cs) 的版本解析、筛选和 303/403/409/503 处理。在 [名单页](../../../src/Graduation.Web/Views/Roster/Index.cshtml) 的 Pending 且 CanReview 分支按 review.approve 单独展示确认动作，显式传入 topicId、applicationId。满额仅限制通过。数据库复用上文 dbo.ReviewTarget，最终决定必须在写锁内完成。
