# 37: 强制先报名后审核

**What to build:** 启用补充规则后，保存批次时拒绝重叠时段，允许无缝切换和中间间隔。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S4 · R1 · R4 · K06 · P05  
**验证**　X01  
**关联**　[用户故事 37](../spec.md#user-stories) · [设计 §12.2](../../毕设报名管理系统_完整设计方案.md) · 返回总览

作为管理员，我希望确保审核起点不早于报名终点，以便防止报名阶段与审核阶段重叠。

## 验收条件

- [x] 界面和服务端均拒绝提前开始审核，检查既有不符合配置并明确提示，不静默修改历史时间。
- [x] 时间相等时不能再报名但可审核。待审学生在报名截止后仍可撤回。

## 对照原设计验证

- **X01**　两窗边界均为拒绝、允许、允许、拒绝。开关关闭时即使在报名期也不能提交。排队至过期的请求拒绝

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · S4 实现和离线回归

从集成 `d75b37c` 开始，前置 #28 已完成。实现提交 `9311bbb`，已合入集成 `189508c`。Windows、SDK 10.0.401。

**启用方式**　先在 020 之后部署 [091 增量](../../../database/091-t37-review-order.sql)，三段 GO 批次同一事务执行，末段绑定现有受限用户 `@AppLogin`。再设 Web 环境变量 `Batches__RequireSequentialWindows=true` 并重启。未设置或 false 保留独立时间窗。Web 从启动配置向 BatchRead、BatchSave 传入 `@RequireSequentialWindows`，不读取表单开关。旧调用省略参数时仍按关闭处理。BatchRead 保留原两个结果集，另用输出参数返回全库最新冲突学年。BatchSave 在授权、版本检查和写锁内拒绝违规设置或重开，错误码 51206。

**已有批次**　列表在筛选或翻页后仍能定位冲突学年，逐行提示，编辑页保留原值并指出错误字段。允许关闭报名，重新打开前须调整时段。启用规则不会改写已存时间、自动关闭已开放批次或追溯改变报名状态。已有冲突批次在人工调整前继续使用原时间。

**本轮实测**　[批次 HTTP 测试](../../../tests/Graduation.Tests/BatchHttpTests.cs) 用本机 Kestrel、测试管理员和内存批次夹具，走实际 MVC、防伪令牌和 Razor。最初提前一分钟未被拦截，接入表单校验后再测发现请求仍到达未配置的数据库存储并返回 503。接通服务端配置后，新增及编辑即使伪造关闭字段也返回 400 并定位审核开始。相等、间隔一分钟以及规则关闭时重叠均返回 303。列表、过滤后提示、编辑原值均通过。

Edge 无头加载离线测试渲染的编辑表单和实际 batches.js，用 checkValidity 检查。初始提前一分钟、改为相等、推迟报名结束一分钟、再留一分钟间隔，修改前全部允许，修改后依次拒绝、允许、拒绝、允许。规则关闭时四者均允许。报名起止相等在两种配置下均拒绝。

执行 `dotnet.exe build Graduation.sln -c Release --no-restore`，0 警告、0 错误。`dotnet.exe tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll` 无参数 24 项、`--roles-http` 1 项、`--menu-http` 3 项、`--race-check` 1 项均通过。

**X01 与待验项**　核对 4477520 至本票 020、040、050、055、060、065 未变化。报名和审核沿用数据库 UTC 左闭右开判断，撤回不检查时间窗。[#28 固定时点](../evidence/28/preflight.db.json) 和 [TEST 记录](../evidence/28/release-sql.txt) 第 30、93 行已验证排队到期拒绝及截止后本人撤回。本轮未重跑排队竞争。已将 091 和 [TEST 回滚夹具](../../../tests/Graduation.Tests/Sql/ReviewOrderFixture.sql) 交给指定 db agent，待确认独占窗口后验证直接写入拒绝、历史冲突、同一交界时刻、间隔、截止后撤回与审核。本人未连接数据库。

### 2026-12-16 · 数据库验收（指定 db agent 执行）

以下结果由指定 db agent 在隔离 `Graduation_Test` 执行并回传，本人未直接连接数据库。

- `database/091-t37-review-order.sql`（SHA-256 `DB2B88E2A1DE3F1EDE6CA55F4802189D4D2BC0392EF7ECC53D4285775F34C08D`）三段 GO 批次在同一事务中部署成功，末段绑定现有受限 `@AppLogin`。
- `tests/Graduation.Tests/Sql/ReviewOrderFixture.sql`（SHA-256 `65FBA414CE791EA13DB144BCEC76982C5FB23AFA1D9483695C24868700FAD5AA`）执行输出 `PASS`。夹具断言覆盖直接调用 `BatchSave` 提前审核返回 51206、默认关闭时重叠批次仍可保存、过滤空页仍回报历史冲突且不改原时间、时间相等和无缝切换可保存、留出间隔可保存、半开区间边界与报名开关关闭时审核不受影响，以及报名截止后待审学生可撤回且审核可办理。
- 验收后 9998 学年无残留，`Graduation_Test` 空闲。

### 2026-12-17 · 最终审查纠正：顺序窗口改为默认强制（已在 TEST 复测，见下）

- 本节取代上面“通过 `Batches__RequireSequentialWindows` 启用、默认关闭”的旧说明。现在 `ReviewStart >= RegEnd` 始终强制，无配置开关：`SqlBatchStore`、`BatchServices`、`BatchForm`、`BatchesController` 均移除绕过分支；`database/091-t37-review-order.sql` 删除 `@RequireSequentialWindows`，`BatchRead` 始终报告全库冲突，`BatchSave` 对新增、编辑和重新开放冲突批次均以 51206 拒绝，历史冲突只提示并保留原值。
- 更新后的 `tests/Graduation.Tests/BatchHttpTests.cs` 通过伪造旧配置 `false` 验证无法绕过，覆盖新建/编辑页面提示、提前审核 400 并定位审核开始、相等边界、留间隔、历史冲突提示、默认拒绝重新开放，以及保存、新增、开关和删除成功后的 303 筛选分页回写。
- 清除进程级数据库连接变量后，Release 构建通过（5 个项目、0 错误、0 警告），默认离线套件退出码 0，全部 PASS；`ReviewOrderFixture.sql` 已改为直接插入历史冲突记录后调用无配置参数的 `BatchRead`/`BatchSave`。
- 未连接数据库。已有 TEST 验收基于旧的可选开关版本，不能作为本次修复的验收依据。待主会话在 `Graduation_Test` 重部署新 `091`，再执行更新后的 `ReviewOrderFixture.sql` 及批次 SQL/HTTP 复测。

### 2026-12-17 · 最终 TEST 复测完成

- 通过受保护事务执行器在 `Graduation_Test` 部署最终 `database/091-t37-review-order.sql`，SHA-256 `C16CCEABCB8981A0BFC9491B9BAC3492FDFF682E0291D8F3FCA21BE9B34150ED`，并先部署最终 `030-topics.sql`。
- `ReviewOrderFixture.sql` 以 self-managed 模式执行，退出码 0，内部断言全部通过并自行回滚。`--batch-sql` 输出 `PASS 批次 HTTP 授权、创建编辑、筛选、北京时间、L=1 确认、版本冲突和报名开关`，验收创建的学年 `2197` 临时批次已清理。
- 真实 TEST 暴露两处测试预期与最终规则或筛选链接不一致。提交 `6e6e1c4` 允许编辑链接保留筛选参数，并把历史重叠报名窗打开开关后的显示断言改为“已截止”加“可审核”。复跑离线默认套件、Release 构建和上述 TEST 入口均通过。
