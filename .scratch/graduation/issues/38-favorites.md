# 38: 收藏课题、取消收藏并查个人清单

**What to build:** 学生从详情收藏或取消，在个人收藏列表中仅见自己的条目。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** done

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S5 · P06 · P07 · R3  
**验证**　按下列验收条件留证  
**关联**　[用户故事 38](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为学生，我希望保存感兴趣的课题，以便稍后比较并决定是否提交报名。

## 验收条件

- [x] 同生同题收藏唯一，重复操作不产生重复行，收藏不占志愿和名额，取消不改变报名。
- [x] 支持检索、分页、空态，已撤回题标明状态且不能报名。禁止查看他人收藏。

## 交接

没有其他工单把本票列为直接前置。

## Comments

### 2026-12-16 · #38 实现与离线验证（真实 TEST 待验收）

从 `codex/graduation-38@189508c` 开始，合入 `codex/graduation-integration@181b89b` 得到合并提交 `6871030`，无冲突。功能实现提交为 `6137531c7c0f3749366883221c7091cdda9a101f`，包含 15 个文件。

- **数据库与权限**　新增 [093-t38-favorites.sql](../../../database/093-t38-favorites.sql)，SHA-256 `CE3C3D238F2009E8390073E926A3BC6ACF6B4B8661FD75054D0812527EFB4309`。脚本含 7 个 GO 批次，由部署器在同一事务中执行，仅末批绑定 `@AppLogin` 并授予四个过程执行权。`dbo.Favorite` 以 `(StudentId, TopicId)` 为联合主键并分别外键引用 `Student` 与 `Topic`，另建学生、收藏时间倒序索引。`AddFavorite`、`RemoveFavorite` 在统一写锁内复核学生身份、启用状态、本人改密状态、会话版本和 `favorite.manage`，不读写报名、志愿或名额表。`FavoriteStatus`、`MyFavorites` 按会话 `@UserId` 隔离并以快照读取，检索题名、分页和撤回状态均在过程中完成。首次部署向 `学生` 角色授予 `favorite.manage`，重跑保留后续改动的说明、启停和角色分配。
- **应用层**　[IFavoriteStore](../../../src/Graduation.Application/Favorites/IFavoriteStore.cs) 与 [SqlFavoriteStore](../../../src/Graduation.Infrastructure/Favorites/SqlFavoriteStore.cs) 封装收藏查询、幂等新增和仅删本人行的取消。新增 [FavoritesController](../../../src/Graduation.Web/Controllers/FavoritesController.cs) 提供 `GET /me/favorites`、`POST /topics/{id}/favorite`、`POST /topics/{id}/unfavorite`，统一要求 `favorite.manage`，POST 走全局防伪校验，返回地址仅允许课题详情或 `/me/favorites`。收藏页 [Index.cshtml](../../../src/Graduation.Web/Views/Favorites/Index.cshtml) 支持题名检索、10/20/50 分页、总条数、空态、撤回状态和取消收藏，撤回行不提供详情链接并标明“不能报名”。[课题详情](../../../src/Graduation.Web/Views/Discovery/Details.cshtml) 按当前会话和已收藏状态显示收藏或取消收藏，[主导航](../../../src/Graduation.Web/Views/Shared/_Navigation.cshtml) 按权限显示“我的收藏”。
- **离线回归**　Windows、.NET SDK 10.0.401、ASP.NET Core 10.0.12。执行 `dotnet build Graduation.sln -c Release --no-restore` 得到 0 警告、0 错误。执行 `dotnet run --project tests/Graduation.Tests -c Release --no-build` 默认 26 项通过，其中包含新增匿名收藏读写检查；追加 `-- --roles-http` 1 项、`-- --menu-http` 3 项、`-- --catalog-http` 2 项、`-- --favorites-http` 6 项全部通过；`./tests/Test-DeploymentPlan.ps1` 2 项通过。`git diff --check` 无输出。
- **专项覆盖**　[FavoritesHttpTests](../../../tests/Graduation.Tests/FavoritesHttpTests.cs) 的离线部分用内存账号、课题和收藏存储，走真实 HTTPS 登录、Cookie、防伪、MVC、Razor 与授权过滤器，覆盖匿名跳转及 401、学生菜单、空态、详情收藏与取消、外部 `returnTo` 拒绝、缺少防伪令牌 400、重复收藏幂等、12 题检索与 10+2 分页、越界与非法分页 400、撤回题列表状态且无详情入口、伪造身份参数不泄露他人收藏、管理员和教师读写 403、失效会话 403，以及 093 离线部署计划只在末批绑定 `@AppLogin`。真实 SQL 过程行为当时尚待 TEST 实测，现已完成，见下方记录。

### 真实 TEST 验收步骤（记录时待执行；现已完成，见下方）

本次未连接数据库，未读取本机秘密文件，未执行 DDL 或 `--favorites-sql`。以下命令仅在 `Graduation_Test` 的独占窗口由指定 db agent 执行。

1. 部署 [093](../../../database/093-t38-favorites.sql)，或使用本机 ACL 保护的 TEST 秘密配置执行 `./tools/Initialize-AuthDatabase.ps1 -DeploymentSecretPath <本机 TEST 部署秘密配置路径> -AppSecretPath <本机 TEST 应用秘密配置路径>`。部署器在同一事务内执行全部数字扩展，093 只在末批绑定受限应用登录，不输出或提交密码。该脚本可重跑，重复部署不覆盖后续权限说明、启停或角色分配。
2. 确保前置账号 `admin` 与 `T01` 已启用且 `MustChangePassword=0`，其口令位于上述本机 TEST 应用配置（`app.json`）中，不在命令、日志或工单中打印。
3. 执行真实 HTTPS 与 SQL 验收命令：

```powershell
dotnet run --project tests/Graduation.Tests -c Release --no-build -- --favorites-sql <本机 TEST 应用秘密配置路径>
```

测试只接受 `Graduation_Test`，在 3838–3937 中选未占用学年创建 `WishLimit=2` 的开放批次，发布 13 道独立课题，新建两名独立学生并保留测试数据。它核对：并发重复收藏后只保留一行；收藏 12 题后仍可提交首份报名，第二份仍因志愿上限 409；取消收藏前后报名编号、RV、状态、提交时间和课题人数不变；收藏检索、10+2 分页和空态；教师撤回后收藏仍保留并标记已撤回、无详情链接，学生直访详情 403、直接报名 409，另一学生首次收藏已撤回题 409；两名学生只能看到各自收藏且伪造身份参数无效；教师读写 403；无权限与过期会话直接调用存储过程均返回 `FavoriteException.Forbidden`。

当时等待 db agent 回传部署输出、验收命令退出码与 PASS 结果；代理结果现已记录在下方，验收条件已勾选。

### 2026-12-16 · #38 合并收尾与 TEST 验收

- **合并**　在 `codex/graduation-38` 合入集成 tip `0cb7a7a0540c32f23adc7d1025a7698119b16f73`，合并提交 `7f66f49`，处理并解决 3 个内容冲突。集成分支已删除 #38 实现，收尾时恢复收藏数据脚本、存储、控制器、视图及测试，并与最新课题关闭字段、退出历史菜单和接口合并。为适配新增的 `ITopicStore` 方法，收藏测试 fake 补齐未使用操作并提供关闭字段空值。
- **离线验证环境**　Windows，.NET SDK `10.0.401`，Release，离线执行，未连接或修改数据库。`dotnet build Graduation.sln -c Release` 退出码 0：6 个项目，0 警告、0 错误。
- **离线回归命令与结果**　`dotnet run --project tests/Graduation.Tests -c Release --no-build` 退出码 0，42 项 PASS；`dotnet run --project tests/Graduation.Tests -c Release --no-build -- --favorites-http` 退出码 0，6 项 PASS；`pwsh -NoProfile -File ./tests/Test-DeploymentPlan.ps1` 退出码 0，2 项 PASS（TEST 基线部署顺序、授权绑定、扩展排序、Demo 独立种子）；合并前后 `git diff --check` 均无输出。部署脚本使用 PowerShell 7.7.0 运行成功。
- **真实 TEST 数据库证据**　由数据库代理在隔离数据库 `Graduation_Test` 完成，非本代理直接执行。脚本 `database/093-t38-favorites.sql` SHA-256 为 `CE3C3D238F2009E8390073E926A3BC6ACF6B4B8661FD75054D0812527EFB4309`；两次独立部署均成功，每次执行 7 个 GO 批次。执行命令为 `dotnet run --project tests/Graduation.Tests -c Release --no-build -- --favorites-sql <本机 TEST 应用秘密配置路径>`，退出码 0，6 项全部 PASS。环境使用测试学年 3838、批次 104、夹具账号 `fixture38-5a3b87c79311`、课题 4642–4654。部署与 SQL 验收均未在票据写入口令、连接串或 Identity 哈希。
- **清理核对**　代理清理了测试夹具，随后执行 inspect 并确认数据库恢复基线；无残留会话或事务。真实库行为已覆盖幂等收藏、收藏不影响报名和名额、取消收藏、检索分页空态、撤回题状态与禁止报名、账号间数据隔离及存储过程授权拒绝。
