# 参考项目优点合并 — 独立 Review

- **Spec**：`.trae/specs/lybox-reference-merge/spec.md`
- **Tasks**：`.trae/specs/lybox-reference-merge/tasks.md`
- **Review 范围**：当前工作树相对 `HEAD` 的全部实现、测试、构建脚本与定点文档变更。
- **约束**：只读 Review；不执行 `git merge`、commit、push；不修改真实用户数据；测试使用临时 `LYBOX_DATA_ROOT`。

## 验收检查点

| AC | 类型 | 独立证据要求 | 状态 |
|---|---|---|---|
| AC-1 | rule | 首页分组/搜索/分类/最近/状态、原 JumpTo Key 与对应 ViewModel/页面测试 | 待独立复核 |
| AC-2 | rule | 三种互斥空状态、前往插件管理/清除筛选命令、中英文资源完整 | 待独立复核 |
| AC-3 | rubric | 首页/导航/主题在四宽度、明暗主题下达到阈值；记录未实测范围 | 待独立复核 |
| AC-4 | rule | 路径优先级、发布/开发默认值、便携回退和 AppBaseDirectory 兼容性 | 待独立复核 |
| AC-5 | rule | 可重入 SQLite 迁移、WAL、按 Key 合并、较新值优先、高版本拒绝和不自合并 | 待独立复核 |
| AC-6 | rule | 文件迁移可重入、来源保留、冲突保护、非法 ID/路径穿越拒绝 | 待独立复核 |
| AC-7 | rule | 插件迁移版本顺序、合并、失败恢复、自定义安全目录、锁/恢复、错误重试与受信边界 | 待独立复核 |
| AC-8 | rule | WebView/HTTP/JS 精确取消、超时/AbortSignal、文档隔离与旧响应抑制 | 待独立复核 |
| AC-9 | rule | 会话过期/撤销/Origin/page/lifetime 绑定及关闭清理 | 待独立复核 |
| AC-10 | rule | win-x64 两种发布实测；共享运行时布局与 apphost 可运行；其他平台仅静态检查并明确限制 | 待独立复核 |
| AC-11 | rule | 宿主核心回归、完整测试与无新增编译错误 | 待独立复核 |
| AC-12 | rubric | 保留既有搜索、分类、最近、描述/状态、面包屑、历史、LRU、窄窗 Overlay、插件兼容与设置清理；无品牌/依赖/测试 fake 越界 | 待独立复核 |

## 已执行的实现者验证（供 Review 复核，不替代独立结论）

- C#：最终 `dotnet test tests/LYBox.Tests/LYBox.Tests.csproj --no-restore -p:UseSharedCompilation=false`，**174/174 通过**；Node **7/7**；`git diff --check` 通过。
- Node：`node --test tests/WebSdk/*.test.mjs`，7/7 通过。
- `git diff --check` 通过。
- Windows Release：`--self-contained=true` 与 `false` 均发布成功；共享模式根 Console `--help`、`plugins list` 退出 0；非自包含 `--version` 退出 0。
- UI：Debug 曾检查约 1600/1024/768/480 宽度、Overlay 与浅色 Hero；最终隔离截图确认首页渲染。未完成原生 WebView 点击、关闭确认按钮和所有插件管理交互。
- 跨平台：仅 workflow/路径静态检查；Linux/macOS 未运行。

## Review History

### Cycle 1

**结果：fail**。独立 Reviewer 复跑 C# 161/161、Node 7/7，确认两项 Major：

1. 数据迁移失败被持久化为 `Error`，下次启动发现过滤和启用条件阻止重试（R1）。
2. 生产 loader 未传 `legacyDataDirectory`，`MergeDataAsync` 永不执行（R2）。

Reviewer 同时指出 AC-3 视觉/交互与 AC-10 跨平台缺少独立实测证据；这些是环境/证据缺口，不是已证实代码缺陷。实现者已将两项 finding 物化到 `tasks.md`，完成修复与宿主级回归。

### Cycle 2

**结果：fail**。R1/R2 的修复方向被认可，C# 166/166、Node 7/7 通过；但 Reviewer 发现六项未解决问题：

1. F1/R3：迁移准备阶段的参数、版本、IO/reparse 异常若不满足特定异常文本，仍被持久化为初始化 `Error`；两个入口均存在。
2. F2/R4：保留 PluginId（如 `plugins`、`logs`）可能使 PendingUninstall 数据清理删除整个受管插件根或日志目录。
3. F3/R5：runner 强制 `DataDirectoryName == PluginId`，违背 FR-5.1 的安全自定义目录名；旧快照发现也需考虑自定义名。
4. F4/R6：插件迁移缺少跨进程互斥；target→previous 与 staging→target 之间崩溃后无 journal/恢复流程。
5. F5/R7：重试成功后旧 `errorMessage` 未清除并可能再次写入 manifest。
6. F6/R8：Windows WebView2 UDF 仍优先写 `%LOCALAPPDATA%\LYBox\WebView2`，未跟随统一 DataRoot。

Advisory：数据库“较新值”按来源库文件 LastWriteTime 排序，而非逐 SettingItem 时间戳；不得声称存在逐行时间戳。UI 四宽度/明暗主题、原生 WebView 点击与关闭确认仍缺完整独立实测；Linux/macOS 未运行。

### Cycle 3

**结果：fail**。Reviewer 复跑 C# 174/174、Node 7/7、`git diff --check`，并确认 R7/R8、journal 主状态机、R1/R2 未见其他阻断；但发现：

1. F1/R9（Critical）：保留名与删除保护缺少 `config`、`WebView2`，恶意 PendingUninstall manifest 仍可删除这些宿主目录。
2. F2/R10（High）：锁获取对所有 IOException/UnauthorizedAccessException 无限重试；锁路径为目录或持续权限/IO 错误时初始化永久等待。
3. F3/R11（Major）：自定义 DataDirectoryName 与 PluginId 不同时，旧来源只补查根级 PluginId，漏掉 `config/PluginId` 与程序目录 `Data/config/PluginId`。

Advisory：数据库缺“较新来源反向覆盖较旧目标”的专门测试；按文件及 sidecar 时间而非逐行时间戳。AC-3 视觉、原生 WebView、关闭确认和非 Windows 仍有证据缺口；AC-10 的共享产物需最终重建/检查。

### Cycle 4

**结果：fail**。R9/R10/R11/A1、C# 176/176、Node 7/7 获确认；AC1/2/4/5/6/8/9/10/11/12 通过，AC3 blocked。唯一阻断为 R12：自定义 DataDirectoryName 只用于迁移目标，`PluginInfo.DataDirectory`、标准 provider 与卸载仍使用 PluginId，导致插件运行读旧目录、重启/卸载不一致。Reviewer 同时确认 R11 的旧候选发现本身有效。

### Cycle 5

**结果：pass**。全新上下文只读 Reviewer 复跑：

- C# `dotnet test tests/LYBox.Tests/LYBox.Tests.csproj --no-build --no-restore`：**177/177 通过**。
- Node：**7/7**；`git diff --check` 通过。
- 产物：win-x64 两个根 exe、`bin/` 宿主 dll、`shared/{Microsoft.NETCore.App,Microsoft.AspNetCore.App}/10.0.15`、`host/fxr/10.0.15/hostfxr.dll` 存在；Console `--help` 与临时 DataRoot 下 `plugins list` 均退出 0。

AC 结论：AC-1/2/4/5/6/7/8/9/10(win-x64)/11/12 pass；AC-3 为证据缺口（实现者自评 3/4，未独立复测四宽度、明暗与 hover/pressed），不构成代码阻断。

R12 复核确认：`PluginDataDirectoryMap` 仅接受安全/保留校验后的名称；迁移成功更新 PluginInfo 与 manifest，发现时恢复；桌面/CLI 使用同一映射；卸载优先读取已验证目录名并保留直接子级/受保护路径断言；改名时旧 PluginId 来源受“DataRoot 直接子级且名称等于 PluginId”限制，其余目录仍排除。真实 loader 测试覆盖旧数据合并、PluginInfo、provider、manifest、重启与卸载。

非阻断遗留（记录不修，均属低风险或边界）：

1. `WebViewIpcHost.cs` 的 `K` 取消消息不带文档版本，`ResetDocument` 后极晚到达的旧 `K` 理论上可能命中新文档同 ID 调用；窗口极窄且无测试。
2. 卸载仅校验 manifest 的 `dataDirectoryName` 名称与受保护路径，不校验 `.lybox-data-version` 归属；被篡改的本地 manifest 可指向另一插件的自定义目录（本地插件本就具备同等文件权限，不构成提权）。
3. runner 的直接子级归属比较使用 `OrdinalIgnoreCase`；Linux 上大小写不同的另一插件目录理论上可被当作旧 PluginId 来源。
4. 插件后续再次更改自定义目录名时，旧自定义目录不作为 legacy 来源，数据保留原处不删除。

Reviewer 侧操作说明：`plugins list` 冒烟在仅设置 `LYBOX_DATA_ROOT` 时，会按既有设计把真实 `%LOCALAPPDATA%\LYBox\appdata.db` 的副本并入临时根；源库未修改，临时根已删除。

证据缺口（与代码无关）：AC-3 视觉 rubric 未独立复测；原生 WebView RPC 点击、关闭确认、真实进程崩溃注入与 Linux/macOS 未实测；数据库“较新值”按主库及 sidecar 文件时间，而非逐行时间戳。

结论：所有已物化 issue（R1–R12、A1）关闭，无剩余阻断问题，Spec 流程通过。
