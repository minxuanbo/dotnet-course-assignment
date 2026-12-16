# 35: 开放期内修改本人的待审陈述

**What to build:** 学生在开放期修改待审报名，教师刷新后看到新内容。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S3 · P07 · P09 · R3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 35](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为学生，我希望在审核前更新个人陈述，以便纠正提交后的错误。

## 验收条件

- [x] 仅本人、开放期、待审核和有效版本可编辑。留空、越权、截止和状态已变化均拒绝。
- [x] 保留原编号、首次提交时间和志愿占用。与审核并发时旧页面不能覆盖最终结果。

## 交接

直接依赖这项工作的后续工单有 [#39 补齐批次、课题与报名的 MVC 维护操作](39-manage-core-records.md)。

## Comments

### 2026-12-16 · #35 实现与验收

- 从集成 `d75b37c` 开始。P09 在本人开放学年的待审核记录下显示“修改个人陈述”，复用 P07 输入校验。读取沿用 `application.mine`，写入沿用 `application.submit`。POST `/me/applications/{id}/statement` 使用会话身份、防伪令牌和原 RV，保存后回到原筛选。P10 沿用现有名单结果集。
- Windows、.NET SDK 10.0.401。匿名 POST 先测得 404，接入路由后为 401。控制器单测覆盖空白、超长及 2000 字输入在无数据库配置时保留草稿并返回 503。`dotnet build Graduation.sln -c Release --no-restore` 0 警告、0 错误，`dotnet run --project tests/Graduation.Tests -c Release --no-build` 通过。Node 单独验证多表单校验互不干扰和按钮文字恢复，未跑浏览器。
- 数据库操作均由指定 db agent 仅在 `Graduation_Test` 执行。增量脚本 `database/090-t35-edit-statement.sql` 依赖 050，两个 GO 批次在同一事务中部署，末批绑定 `@AppLogin`。部署前调用返回 SQL 2812，重复部署两次均成功，无效会话均返回 51500。新过程与审核共用 `Graduation.Write.v1`，取锁后用数据库时间判窗，只更新 Statement，RV 自动推进。
- db agent 执行 `dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll --statement-sql <本机测试配置>`，使用 #12、#14 夹具及独立学年 3535，耗时 11899 ms，退出码 0。其他学生和无权限教师 403，缺防伪、空白、超长、缺失或畸形版本 400。本人修改 303，编号、首次时间、待审状态、志愿占用不变，教师刷新见新内容。旧编辑、旧审核、关闭开关和自然截止均 409。
- 同一 RV 并发修改与审核不通过，实测修改 303、审核 409。教师刷新后审核 303，再用旧 RV 或已处理记录的当前 RV 修改均 409，最终版本与结果不变。3535 批次已关闭，验收数据保留，代理复核无遗留事务。两项验收完成，未涉及 #36 附件。
