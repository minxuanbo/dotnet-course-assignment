# 14: 教师查看本题名单并作出不通过决定

**What to build:** 教师查看本题全部状态的报名和陈述，填写或留空理由后判为不通过，学生端同步显示。

**Blocked by:** [#12 提交个人陈述并查看我的报名](12-apply.md)

**Status:** ready-for-agent

**范围**　基础交付 · 审核与退出 · 第 14 周  
**需求**　C4 · 功能 D2 · R4 · R9 · P10 · P09 · K06 · K07  
**验证**　V14 · V16 · X09 · U06 · U08 · U10  
**关联**　[用户故事 14](../spec.md#user-stories) · [设计 §2、§4–§8](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为指导教师，我希望查阅本题学生资料并逐份给出不通过决定，以便让学生清楚知道审核结果。

## 验收条件

- [ ] 名单支持搜索、状态筛选和分页，显示学号、姓名、专业、陈述、时间与处理记录。先限制参与范围再计算总数。
- [ ] 只允许本题指导教师在审核期内处理已发布课题的待审记录。登记审核人与时间，空理由显示“未填写理由”，不占名额且不改变其他报名。
- [ ] 不得通过替换路径课题号或报名号访问其他课题。过期版本冲突时刷新，已满课题仍可处理不通过。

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
