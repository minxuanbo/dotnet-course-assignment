# 50: 导出已授权的学生名单

**What to build:** 管理员从批次统计名单导出与当前筛选一致的 Excel 文件。

**Blocked by:** [#49 管理员查看批次统计和未匹配名单](49-global-statistics.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　G4 · T3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 50](../spec.md#user-stories) · [设计 §12.1](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望将当前筛选的名单导出为 Excel，以便在授权范围内完成线下核对。

## 验收条件

- [x] 导出时重新校验权限和筛选范围，行数与数据库结果一致，仅含必要字段，不暴露口令和无关学生信息。
- [x] 姓名等用户输入按文本保存，核对空结果、中文和学号前导零。登记导出组件的版本和原始许可。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · 离线实现与待 TEST 数据核验

- **实现**　统计页为所选学年提供 XLSX 下载。导出请求重新读取当前 Cookie 会话和 `year`，复用 `IStatisticsStore.ReadAsync` / `dbo.GlobalStatistics`，由存储过程再次验证当前会话版本及 `statistics.read`，并按实时数据库未匹配结果生成名单。只输出学号、姓名、专业三列；空名单仍输出带表头工作表。所有表头和数据使用 OOXML `inlineStr`，用户内容不会被解释为公式；学号作为文本保留前导零。
- **导出实现与许可**　无新增第三方组件。使用 .NET SDK `10.0.401` 随附的 `System.IO.Compression`、`System.Xml.Linq` 和运行库 API；遵循 .NET 所附 MIT 许可，无单独第三方组件版本、NOTICE 或额外许可影响。
- **离线验证环境**　Windows PowerShell `7.7.0`、.NET SDK `10.0.401`。`dotnet build Graduation.sln -c Release`：6 个项目，0 警告、0 错误。`dotnet run --project tests/Graduation.Tests -c Release --no-build`：默认离线套件通过。新增检查解包并读取 XLSX XML，覆盖工作簿部件和内容类型、三列最少数据、文本单元格及公式防护、中文、学号 `002026` 前导零、空名单、当前身份和筛选重新查询、无效学年、存储拒绝和撤权。
- **未验证范围**　本工作树未连接数据库。实际 TEST 的名单与数据库快照一致性留给数据库验收代理核对；导出和相关授权均只经离线 HTTP / 假存储行为测试。

### 2026-12-16 · TEST HTTP 导出验收

- **入口**　`LoginTests` 增加 `--statistics-sql <本机应用秘密配置路径>`，转发至 `StatisticsHttpTests.RunSqlAsync`。SQL 验收通过真实管理员 Cookie 请求 `/statistics/export?year={year}`，要求 200、XLSX MIME、文件名含学年，并把工作表每行三列与 `GlobalStatistics.Unmatched` 精确比较；S01 导出应为 403，缺少或非法学年应为 400。离线与 SQL 共用 XLSX 解包和文本单元格断言。
- **真实 TEST 环境与命令**　数据库代理使用本机应用秘密配置连接 `Graduation_Test`，在仓库根目录以 Release 已构建产物执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --statistics-sql "<本机 TEST 应用秘密配置>"`，退出码 `0`。配置路径及凭据未输出或记录。
- **真实结果**　PASS：管理员读取学年 `8535` 统计，课题 `1`、报名 `1`、录取 `0`、参与 `1178`；PASS：#50 XLSX 与数据库未匹配名单逐行逐列一致，学年 `8535`、`1178` 行、三列，中文和学号均按文本输出且无公式；PASS：`S01` 导出返回 `403`，非法或缺少学年返回 `400`；PASS：#49 `GlobalStatistics` 拒绝无权限学生及错误会话版本。
- **范围与副作用**　此次为对真实 TEST 的只读验收，没有写入数据库，也未输出秘密。结合前述离线用例，验收条件已完成；导出组件仍为 SDK 随附 .NET API，无新增第三方依赖，版本与 MIT 许可记录见“导出实现与许可”。

### 2026-12-17 · 最终审查修复离线回归（已在 TEST 复测，见下）

- 根因修复：`/statistics/export` 现在重新读取当前会话、`year` 与 `q`，以 `pageSize = int.MaxValue` 查询完整匹配集，不再只导出当前列表页；学号/姓名/专业搜索和 `UnmatchedTotal` 与 #49 共用同一 `GlobalStatistics` 过程。查询参数中的 `page`/`pageSize` 不限制导出范围。
- 默认离线套件中 `StatisticsHttpTests.OfflineAsync` 先请求 `/statistics/export?year=2027&q=分页&page=2&pageSize=10`，断言导出表头外仍有完整 12 行匹配集而非第 2 页 2 行；同时保留 XLSX 结构、文本单元格、中文、前导零、空名单、公式防护和权限拒绝断言。清除进程级数据库连接变量后 Release 构建通过（5 个项目、0 错误、0 警告），默认套件退出码 0，全部 PASS。
- `--statistics-sql` 现新增真实 TEST 的 `q` 搜索完整导出对照，以及搜索总数和第一页/第二页核对。未连接数据库；待主会话重部署 `106` 后运行 `--statistics-sql <本机 TEST 应用秘密配置>` 并核对新增 PASS。

### 2026-12-17 · 最终 TEST 复测完成

- 部署最终 `database/106-global-statistics.sql` 后，在 `Graduation_Test` 执行 `--statistics-sql`，全部只读断言 PASS。
- 真实 HTTPS 导出与数据库未匹配名单逐行逐列一致。学年 `8535` 的 XLSX 为 20 行，软件工程搜索完整导出为 33 行，不受当前页 `page` 与 `pageSize` 限制。中文和带前导零学号均以文本单元格输出。
- `S01` 导出返回 `403`，缺少或非法学年返回 `400`。此次验收没有写入数据库。导出组件仍仅使用 SDK 随附 .NET API，无新增第三方依赖。
