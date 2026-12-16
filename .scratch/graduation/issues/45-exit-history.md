# 45: 按办理人和时间检索退出记录

**What to build:** 管理员只读检索退出记录，可按课题、时间和办理人核对详情。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　官方选做 · 官方选做 · 基线验收后按需纳入  
**需求**　E2 · R6  
**验证**　按下列验收条件留证  
**关联**　[用户故事 45](../spec.md#user-stories) · [设计 §12.1](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为管理员，我希望筛选已退出的报名及其办理信息，以便追溯学生离开课题的经过。

## 验收条件

- [x] 列表显示学生、课题、办理人、时间、理由，并能追溯原通过时间，支持分页和空态。
- [x] 只有查询权不产生教师办理权，其他账号无法看到全局退出信息。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 实现与无库验证（真实 TEST 待验）

**代码状态**　分支 `codex/graduation-45`，起点 `8e65315`。实现提交 `429c2fdf9939a01ef071f1b988181c885741a891`；已合并最新集成 `181b89b913bbb3f03982a8391246360abc4220a6`，合并提交 `e870caaf595be25bfb4ba2a3641d3e37fa5996b0`。冲突已合并保留 #34 的 `--several-topics-sql`、#40 的权限目录入口及测试，以及本票入口。未向集成、远端或其他工作树写入，未连接数据库。

**实现范围**　[102-exit-history.sql](../../../database/102-exit-history.sql)（SHA-256 `549C7BA911DA4CF5C16E6D8B09AECFA88F16B81A2C82112225049D68FEEDA5BC`）分两个 `GO` 批次，部署器在单事务中执行并在末批绑定 `@AppLogin`。`dbo.ExitHistory` 在 `SNAPSHOT` 事务中校验启用账号、未处于首次改密、会话版本及有效 `exit.read` 权限，返回总数和按退出时间、报名编号倒序的分页记录；支持课题题名、办理人姓名或工号、北京时间左闭右开区间筛选，空结果返回 0 条。无效权限统一返回 `51700`，非法分页、长度或时间范围返回 `51701`，部署账号错误返回 `51702`。权限按首次引导写入，重复部署不改写后续说明、启停或授权；`exit.read` 只初始分配给管理员角色，不改变教师已有 `exit.record`，仅向专用应用用户授予 `dbo.ExitHistory` 的执行权。

**页面与边界**　`/exit-history` 与主导航入口均受 `exit.read` 控制；页面只提供 GET 查询，显示学生、课题、办理人、退出时间、理由及原通过时间，支持组合筛选、每页 10/20/50 条、总数、上一页/下一页、全局空态及筛选空态。查询权不附带 `exit.record`，仅有 `exit.record` 的教师与无权限学生均被拒绝。Razor 按文本编码退出理由，响应禁止缓存。

**本轮实测**　Windows，.NET SDK `10.0.401`，共享 ASP.NET Core `10.0.12`。`dotnet build Graduation.sln -c Release --no-restore` 为 6 个项目、0 错误、0 警告。Release 测试程序集无库结果：无参数 29 项、`--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项、`--exit-history-http` 4 项、`--race-check` 1 项全部通过；最后一项仅复核既有竞争证据，本轮未重跑竞争。`--exit-history-http` 覆盖菜单随 `exit.read` 显示、教师和学生拒绝、只有查询权不能办理退出、只读页面无办理表单、理由编码、组合筛选及分页链接、空态、非法参数 400、存储层 403/400/503 映射。`--deployment-plan database Graduation_Test` 确认顺序为 `092` 后执行 `102-exit-history.sql @AppLogin=2`，仅末批绑定。

**真实 TEST 验收（待执行）**　凭据沿用主会话持有的既有本机受限应用配置文件路径，即下例 `$appPath`（包含 `Graduation_Test` 连接串及 `admin`、`T01`、`S01` 口令，要求测试账号已完成首次改密；本轮交接未提供新的具体路径，真实路径和口令不入库）：

```powershell
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --exit-history-sql $appPath
```

执行前由部署方仅在隔离 `Graduation_Test`、`092` 之后按 `GO` 在同一连接和事务部署 `102-exit-history.sql`，末批绑定现有受限应用数据库用户，不重跑种子；再以同一脚本验证重复部署仍成功且不改写授权。待确认项：`102` 两个批次实际部署成功、重复部署幂等、应用身份仅新增 `dbo.ExitHistory` 的 EXECUTE、`exit.read` 仅新增一次并仅授予管理员角色、教师保留 `exit.record`、管理员未获 `exit.record`。随后执行上述只读 TEST 验收，核对真实过程对教师、学生及无效会话返回 `51700`、非法参数返回 `51701`，真实退出记录的字段、三类筛选、排序、分页总数/越界/空态，以及真实 HTTPS 页面的管理员入口、角色授权页、无办理入口和学生/教师 403。该入口要求测试库至少有一条已退出记录；执行时先核对现有夹具。以上真实库与浏览器表现尚未验证，两个验收项保持未勾选。

### 2026-12-16 · 隔离 TEST 数据库验收（指定 db 代理执行）

以下结果由指定 db 代理在隔离 `Graduation_Test` 执行并回传，本实现子代理未直接连接数据库。

- `database/102-exit-history.sql` 按 `GO` 分批在同一事务内连续部署两次均成功，重复部署保持幂等，末批绑定现有受限应用数据库用户。
- 授权核对通过：`exit.read` 仅授予管理员角色，教师保留办理权 `exit.record` 且没有 `exit.read`，管理员未获得 `exit.record`。
- 真实 SQL 与 HTTPS 验收 5 项全部 `PASS`，覆盖权限拒绝、课题/办理人/时间筛选、分页及总数 22、空态、只读入口无办理表单。
- 验收后无新增数据残留，`Graduation_Test` 已释放并空闲。
- 已确认最新 `codex/graduation-integration` 为 `181b89b913bbb3f03982a8391246360abc4220a6`，且已通过合并提交 `e870caaf595be25bfb4ba2a3641d3e37fa5996b0` 包含在当前分支。
