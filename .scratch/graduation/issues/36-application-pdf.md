# 36: 为报名附上可选 PDF

**What to build:** 学生可不附文件或附一份 PDF，本人和本题指导教师能受控读取。

**Blocked by:** [#28 逐项验收官方必做范围](28-baseline-acceptance.md)

**Status:** ready-for-agent

**范围**　录音补充 · 录音补充 · 基线验收后按需纳入  
**需求**　S3 · P07 · P09 · P10 · R9  
**验证**　按下列验收条件留证  
**关联**　[用户故事 36](../spec.md#user-stories) · [设计 §12.2](../../../毕设报名管理系统_完整设计方案.md) · [返回总览](../../../工单总览.md)

作为学生，我希望随报名提交一份 PDF 材料，以便让获授权的指导教师了解补充信息。

## 验收条件

- [ ] 仅收单个不超过 5 MB 的 PDF，同时验证类型、文件头和长度。无附件仍可报名。
- [ ] 随机存储键、静态公开目录之外保存。下载按每次请求校验身份和课题，不能跨学生或跨题读取，失败不留孤立文件。
- [ ] 与 #35 同时交付时，替换后保持报名编号不变，编辑失败保留原附件并清理临时文件。

## 交接

没有其他工单把本票列为直接前置。

## Comments

完成后追加实际结果、验证环境和脱敏证据。

### 2026-12-16 · 实现与离线验证（真实 TEST 待验）

- 从 `e1b2dca` 接管并保留工作树内未提交实现，形成功能提交 `a2e57d0`；随后合入 `codex/graduation-integration` 的 `181b89b`，合并提交 `91ce83a`，测试与收敛提交 `c1d7149`。已核对 `181b89b` 是当前 `codex/graduation-36` 的祖先。未推送。
- 报名与待审修改均可选单个 PDF：服务端检查 `application/pdf`、`.pdf` 扩展名、`%PDF-` 文件头、5 字节至 5 MB 长度，拒绝多文件；浏览器空文件框按无附件处理。无附件提交不写 `PdfKey`，编辑不选新文件时以 `COALESCE(@PdfKey, PdfKey)` 保留原附件。
- 文件以 `Guid.NewGuid().ToString("N")` 命名并保存到静态目录外；默认目录为内容根下 `App_Data/application-pdfs`，配置目录若落在 `wwwroot` 内会在启动时拒绝。写入后调用数据库提交，任一步失败都会删除新文件；只有替换成功并拿到旧键后才删除旧文件。替换只更新原 `Application` 行，保留报名编号与首次提交时间。
- `GET /applications/{id}/pdf` 每次请求调用 `dbo.ReadApplicationPdf`：复核账号启用、会话版本、本人 `application.mine` 或本题 `roster.read` 与 `TopicScope`（主指导或已接受联指）。其他学生、未参与/跨题教师返回 403，无键或文件缺失返回 404；响应固定为附件且全站 `no-store`。
- SQL 兼容已核对：`096` 保留 #35 的本人、待审、开放期、RV 与统一写锁校验；不改 #37 的 `BatchRead/BatchSave`；部署顺序在 #40 的 `092` 之后，所有权限判断继续读取启用的 `EffectivePermission`。旧四参 `SubmitApplication` 调用与只改陈述的五参 `EditApplicationStatement` 调用可由默认 `@PdfKey = NULL` 兼容。
- 环境：Windows、.NET SDK `10.0.401`。`dotnet build Graduation.sln -c Release --no-restore` 为 0 警告、0 错误；`dotnet run --project tests/Graduation.Tests -c Release --no-build` 29 项 PASS，新增覆盖 MIME/扩展/文件头/空文件/多文件/5 MB 边界、静态目录隔离、随机命名、提交与编辑失败清理、下载中替换、无附件报名、逐次鉴权下载、冲突/越权保留原附件。同构建另跑 `--roles-http` 1 项、`--menu-http` 3 项、`--catalog-http` 2 项，均通过。
- 无库部署预览 `dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll --deployment-plan database Graduation_Test` 显示 `092-t40-permission-catalog.sql @AppLogin=6`、`096-t36-application-pdf.sql @AppLogin=8`，未读取凭据或连接数据库。
- 数据库增量 `database/096-t36-application-pdf.sql` SHA-256：`8B81BCF4E028FDE7C60913E10CDF0C560D951BD17DE9146330026B042FFC8C32`。
- **待 DB 验收**：本人未连接数据库，三个验收框均暂不勾选。指定 db agent 在隔离 `Graduation_Test` 用部署器原子应用 `096`（前置 `092`，须在 Web 升级前完成），确认 #12、#14 夹具可用后执行：

  ```powershell
  dotnet tests/Graduation.Tests/bin/Release/net10.0/Graduation.Tests.dll --pdf-sql $appSecretPath
  ```

  `$appSecretPath` 为本机 ACL 保护的 `Graduation_Test` 应用配置 `app.json` 路径（由负责人用 `tools/New-AuthSecretDirectory.ps1 -PrepareDeployment` 创建或现有受限路径）；口令只由进程从该 JSON 读取，不写入命令或报告。本工作树未发现或读取秘密文件。

- `--pdf-sql` 将走真实 HTTPS 和 `Graduation_Test`：验证旧调用与无效会话；非法文件头 400 且不落库/落盘；带 PDF 与无附件报名；仅改陈述保留键；替换更新键并删除旧文件且报名编号、首次时间不变；本人、主指导、已接受联指可下载，其他学生与跨题教师 403；旧版本替换 409、其他学生替换 403 且原附件保留、临时文件回收。脚本使用独立学年 `3550–3564` 和系统临时目录 `%TEMP%\graduation-pdf-36\<runId>`，通过后关闭批次并输出标记与附件目录，仍待指定 db agent 执行并回填结果。
