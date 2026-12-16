# 50: 导出已授权的学生名单

**What to build:** 管理员从批次统计名单导出与当前筛选一致的 Excel 文件。

**Blocked by:** [#49 管理员查看批次统计和未匹配名单](49-global-statistics.md)

**Status:** in-progress

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　G4 · T3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 50](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望将当前筛选的名单导出为 Excel，以便在授权范围内完成线下核对。

## 验收条件

- [ ] 导出时重新校验权限和筛选范围，行数与数据库结果一致，仅含必要字段，不暴露口令和无关学生信息。
- [ ] 姓名等用户输入按文本保存，核对空结果、中文和学号前导零。登记导出组件的版本和原始许可。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 离线实现与待 TEST 数据核验

- **实现**　统计页为所选学年提供 XLSX 下载。导出请求重新读取当前 Cookie 会话和 `year`，复用 `IStatisticsStore.ReadAsync` / `dbo.GlobalStatistics`，由存储过程再次验证当前会话版本及 `statistics.read`，并按实时数据库未匹配结果生成名单。只输出学号、姓名、专业三列；空名单仍输出带表头工作表。所有表头和数据使用 OOXML `inlineStr`，用户内容不会被解释为公式；学号作为文本保留前导零。
- **导出实现与许可**　无新增第三方组件。使用 .NET SDK `10.0.401` 随附的 `System.IO.Compression`、`System.Xml.Linq` 和运行库 API；遵循 .NET 所附 MIT 许可，无单独第三方组件版本、NOTICE 或额外许可影响。
- **离线验证环境**　Windows PowerShell `7.7.0`、.NET SDK `10.0.401`。`dotnet build Graduation.sln -c Release`：6 个项目，0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build`：默认离线套件通过。新增检查解包并读取 XLSX XML，覆盖工作簿部件和内容类型、三列最少数据、文本单元格及公式防护、中文、学号 `002026` 前导零、空名单、当前身份和筛选重新查询、无效学年、存储拒绝和撤权。
- **未验证范围**　本工作树未连接数据库。实际 TEST 的名单与数据库快照一致性留给数据库验收代理核对；导出和相关授权均只经离线 HTTP / 假存储行为测试。

### 2026-12-16 · TEST HTTP 导出验收入口

- **入口**　`LoginTests` 增加 `--statistics-sql <本机应用秘密配置路径>`，转发至 `StatisticsHttpTests.RunSqlAsync`。SQL 验收通过真实管理员 Cookie 请求 `/statistics/export?year={year}`，要求 200、XLSX MIME、文件名含学年，并把工作表每行三列与 `GlobalStatistics.Unmatched` 精确比较；S01 导出应为 403，缺少或非法学年应为 400。离线与 SQL 共用 XLSX 解包和文本单元格断言。
- **数据库代理命令**　在本机秘密配置指向已授权的 `Graduation_Test` 且包含 `admin`、`S01` 已改密账号后，从本仓库根目录执行：`dotnet run --project tests/Graduation.Tests -c Release --no-build -- --statistics-sql "<本机应用秘密配置路径>"`。将占位路径替换为代理本机配置文件路径。
- **状态**　保留上方离线实现及离线测试证据。本次未连接数据库；真实 `Graduation_Test` 验收仍待数据库代理执行。结果取得前，本票保持 `in-progress` 且验收框未勾选。代理通过后由主会话回填 TEST 环境、命令和脱敏结果并更新验收状态。
