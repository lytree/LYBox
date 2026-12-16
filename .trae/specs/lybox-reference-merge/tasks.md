# 实施任务清单

## 任务依赖与验收映射

建议顺序：基线与路径 → 数据迁移 → 插件迁移 → 首页逻辑 → 首页与导航视觉 → 会话 → RPC 取消 → 共享运行时 → 总体验证。数据迁移与 RPC 可在路径契约完成后并行，但不得同时修改同一启动文件。

---

## Task 1: 建立统一应用路径与启动早期初始化

- **Status**: completed
- **Priority**: high
- **Depends On**: None
- **Maps to AC**: AC-4、AC-11
- **涉及文件**：
  - 新增 `src/Layout/LYBox.Layout.Core/Services/ApplicationPaths.cs`（或同职责的 `Paths/` 实现）。
  - 修改 `src/Layout/LYBox.Layout.Core/Services/PluginDataDirectoryProvider.cs`、`ServiceCollectionExtensions.cs`、`RuntimeProfile.cs`。
  - 修改桌面 `Program.cs` / `App.axaml.cs` 与 Console 启动/CLI 清单入口。
  - 修改 `PluginLoader.cs`、控制台 `PluginManifestCatalog.cs` 的默认插件根解析。
  - 保持 `LYBoxEnv`、`WellKnownPaths` 为环境变量和目录名的单一来源。
- **实施内容**：
  1. 区分 `AppDirectory`（实际程序集目录）、`LauncherRoot`（根启动器或开发输出）、`DataRoot`、`PluginsDirectory`、`LegacyUserDataRoot`、`LegacyProgramDataRoot`。
  2. 发布布局以根目录存在 `bin/LYBox.Launcher.Desktop.dll` 或启动器位置判定；开发输出默认用户目录。
  3. 优先级：显式 `LYBOX_DATA_ROOT` > 便携模式 > 默认用户目录。提供明确的 `LYBOX_PORTABLE` 开关与 portable 标记；正式发布布局默认便携。
  4. 启动最早期解析并探测可写性；失败时警告并回退用户目录。日志系统尚未初始化时使用 stderr/启动路径报告，不重复探测。
  5. 数据库、日志、插件数据、设置和安装目录使用同一 `DataRoot`；保留 `AVALONIA_EXTRA_PLUGINS_PATH` 只读外部插件路径。
  6. 对旧 `plugins/` 保持发现兼容；若新目录与旧目录并存，明确只读旧来源和可写新来源的优先级，禁止同一插件 ID 被重复加载。
- **Test Requirements**：
  - `rule`：使用临时目录验证开发/发布布局、环境变量、显式便携开关和用户目录回退；断言路径均为完整路径且符合优先级。证据：新增路径单元测试。
  - `rule`：模拟不可创建/不可写目录时返回用户目录并产生警告，不抛出到启动入口。证据：测试及启动日志。
  - `rule`：现有 `LYBOX_DATA_ROOT` 测试和 `PathsReport` 输出不回归。证据：测试结果。
- **Completion Evidence**：
  - 新增 `ApplicationPaths`/`HostDataBootstrap`，桌面、Console 与插件目录统一使用 `DataRoot`；`ApplicationPathsTests` 覆盖开发/发布、覆盖优先级、便携开关和回退。
  - 发布版路径 dump 实测 `AppBaseDirectory=<root>/bin/`、`HostDataRoot=<临时目录>`、`LogsDir=<DataRoot>/logs`；Console `plugins list` 从临时 `DataRoot/plugins/LYBox.Plugin.DateTime` 发现插件。
  - `LYBOX_DATA_ROOT` 不可写时明确失败；默认可携目录不可写回退用户目录。最终 `dotnet test` 161/161 通过。

## Task 2: 实现可重入的文件与 SQLite 数据迁移

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 1
- **Maps to AC**: AC-5、AC-6、AC-11
- **涉及文件**：
  - 新增 `src/Layout/LYBox.Layout.Core/Services/ApplicationDataMigration.cs`。
  - 新增 `src/Layout/LYBox.Layout.Core/Data/ApplicationDatabaseMigration.cs`。
  - 扩展 `PluginPathValidator.cs` 的直接子路径/常规路径校验。
  - 新增 `tests/LYBox.Tests/DataMigration/*.cs`。
- **实施内容**：
  1. 在目标数据库正式 EF Migrate 前，备份旧 `appdata.db` 及必要的 WAL 一致性快照到临时文件；不得直接移动活动 WAL/SHM。
  2. 对备份执行 EF migration；拒绝由更新版本宿主创建的数据库。按 SettingItem.Key 合并，记录来源和最后写入时间，目标较新值不被旧值覆盖。
  3. 文件迁移覆盖宿主配置、插件数据和旧已安装插件；逐文件复制，不覆盖不同内容的目标文件，冲突保留并记录。
  4. 使用锁、迁移记录和临时 staging；完成后保留旧目录，只写入已处理标记。崩溃后可重新执行。
  5. 迁移失败不删除来源，不让临时备份被误认为正式数据库；清理仅针对本次创建的临时文件。
- **Test Requirements**：
  - `rule`：两个含不同/相同 Key 的临时 SQLite 数据库合并后无重复 Key，较新值胜出，旧库仍存在，重复执行结果不变。证据：TUnit 集成测试。
  - `rule`：高版本数据库抛出明确异常且源文件字节不变。证据：测试。
  - `rule`：文件冲突不覆盖、路径穿越被拒绝、重复迁移不重复复制。证据：临时目录测试。
- **Completion Evidence**：
  - `ApplicationDataMigration` 只补缺文件、跳过运行时/缓存并保留旧来源；`ApplicationDatabaseMigration` 用 SQLite 在线备份（含打开的 WAL 库）、EF migration、按库写入时间合并 SettingItem.Key，并拒绝高版本数据库。
  - `DataMigrationTests` 覆盖 WAL 备份、同/异 Key 合并、较新值优先、高版本源库字节不变、目标库不自合并、文件冲突与重入、嵌套数据根不递归；另覆盖同一来源多个已知旧库位置。
  - 宿主锁与来源完成标记位于 `.migration/`；临时 `.merge-*` 仅在本次迁移路径创建和清理。

## Task 3: 接入启动迁移与插件数据版本契约

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 2
- **Maps to AC**: AC-6、AC-7、AC-11
- **涉及文件**：
  - 新增 `src/Plugin/LYBox.Plugin.Shared/IPluginDataMigration.cs`。
  - 新增 `src/Layout/LYBox.Layout.Core/Services/PluginDataMigration.cs`。
  - 修改 `PluginLoader.cs` 的初始化流程与错误分类。
  - 修改桌面 `App.axaml.cs`、Console CLI 宿主初始化顺序。
  - 新增 `tests/LYBox.Tests/Plugins/PluginDataMigrationTests.cs`。
- **实施内容**：
  1. 契约包含稳定的数据目录名、当前版本、未版本化版本、`UpgradeDataAsync`、`MergeDataAsync`，并附中文 XML 注释和默认兼容值。
  2. 在插件 `InitializeAsync` 前检测 `IPluginDataMigration`（插件实例或元数据对象），只处理位于可信安装目录内的插件。
  3. staging 复制 → 逐版本升级 → 旧快照合并 → 写归属/版本标记 → previous/current 替换；失败恢复 previous。
  4. 桌面在插件发现前执行宿主路径/数据库迁移；控制台在加载插件命令前执行同一逻辑。无插件命令的 `--help/version` 不强制迁移。
  5. 迁移失败不保存为“初始化成功”，错误信息明确区分数据迁移与 Initialize；保持失败后下次启动重试。
- **Test Requirements**：
  - `rule`：假实现记录升级版本顺序并验证合并被调用；成功标记和目标内容正确。证据：测试 fake 与断言。
  - `rule`：升级抛错后原目录保留/恢复，异常包含版本范围，重试可再次执行。证据：测试。
  - `rule`：无效目录名、Host 保留名、越界路径和错误归属标记被拒绝。证据：测试。
  - `rule`：未实现接口的插件不会进入迁移流程。证据：测试。
- **Completion Evidence**：
  - 新增可选 `IPluginDataMigration` 与 `PluginDataMigrationRunner`，在 InitializeAsync 前执行；staging/previous 替换、版本顺序、旧快照合并、归属/版本标记和失败恢复由 `PluginDataMigrationTests` 的测试 fake 验证，fake 未进入宿主。
  - 可信边界为 `DataRoot/plugins` 的直接子目录且程序集位于该目录；目录名可与清单 PluginId 不同，外部 `AVALONIA_EXTRA_PLUGINS_PATH`、嵌套目录、越界 ID 和 reparse point 不迁移。该边界与回归测试一致。
  - 桌面/Console 在插件发现前执行宿主迁移；`--help/--version` 不强制迁移。迁移异常与 Initialize 异常使用不同错误前缀。

## Task 4: 首页 ViewModel 的分组、引导和状态整理

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 1（可与 Task 2/3 并行）
- **Maps to AC**: AC-1、AC-2、AC-12
- **涉及文件**：
  - `src/Layout/LYBox.Layout.Core/ViewModels/IntroductionDemoViewModel.cs`
  - 同目录新增/扩展 `ToolCatalogGroup` 等小型展示模型（优先复用现有 `ToolCategoryItem`，避免重复模型）。
  - `src/Layout/LYBox.Layout.Core/Resources/Strings.resx`、`Strings.zh-CN.resx`
  - 新增 `tests/LYBox.Tests/ViewModels/HomeCatalogTests.cs`；若直接引用 Ursa 测试成本过高，则抽出纯目录构建逻辑到 Core 后测试。
- **实施内容**：
  1. 保留现有 `_allItems`、分类、搜索和最近使用语义，增加 `ToolGroups`、标题/说明/空状态/发现入口所需属性与命令。
  2. 未搜索、未选具体分类时按父级分组；搜索或分类筛选时展示匹配结果。分类页继续只展示本组。
  3. 无工具、无搜索结果、筛选无结果分别提供正确标题、说明、清除筛选和插件管理导航。
  4. 仅在合适场景展示插件发现卡片；已有工具时不抢占首页主要区域。
  5. 新增中英文化文案，沿用 `ILocalizationService.GetString(key, fallback)`；语言/菜单变化后刷新分组与空状态。
- **Test Requirements**：
  - `rule`：使用内存菜单数据验证分组、组计数、搜索、分类、最近项及原 Key 导航；不启动 Avalonia。证据：ViewModel/目录构建测试。
  - `rule`：三种空状态互斥，清除筛选和打开插件页命令发送预期消息。证据：测试。
  - `rule`：所有新增资源键在两种 resx 中存在且值非空。证据：资源 XML 测试或脚本检查。
- **Completion Evidence**：
  - 新增 `ToolCatalogLogic` 并扩展首页 VM，保留原 `_allItems`、最近访问、描述/状态和 Key 导航；分组、计数、搜索/分类扁平结果、三种空状态、清除筛选与插件管理入口由 `ToolCatalogLogicTests`、`HomeCatalogTests` 覆盖。
  - 中英文资源键集合一致且非空；语言/菜单变化后刷新分组与空状态。
  - 最终 161 项 C# 测试全部通过，其中包含上述目录与导航回归。

## Task 5: 首页、导航和明暗主题的视觉合并

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 4
- **Maps to AC**: AC-1、AC-3、AC-12
- **涉及文件**：
  - `src/Layout/LYBox.Layout.Ursa/Pages/IntroductionDemo.axaml(.cs)`
  - `src/Layout/LYBox.Layout.Ursa/Views/MainView.axaml(.cs)`、`MainWindow.axaml(.cs)`
  - `src/Layout/LYBox.Layout.Ursa/Theme/Controls/NavMenu.axaml`
  - `src/Layout/LYBox.Layout.Ursa/Theme/FluentDesign/FluentDesignStyles.axaml`
  - `Light.axaml`、`Dark.axaml`、`Theme/Themes/Shared/NavigationMenu.axaml`（按实际缺失项）
  - `Pages/PluginManagementPage.axaml`（仅定点视觉改进）
- **实施内容**：
  1. 复用现有 `ToolCardTemplate`，增加分组标题/计数、全部工具分隔线、Hero 说明、图形化空状态和插件发现操作。
  2. 用参考 `ToolCardPanel` 的按可用宽度测量/排列思路或修正现有 UniformGrid 间距，确保无卡片右边距造成的横向溢出；不保留两套冲突网格实现。
  3. 合并导航项高度、margin、选中指示条宽度和 separator margin 的有效修正；保留 LYBox 现有 Overlay、标题栏、面包屑与缓存。
  4. 补齐缺失的 Hero、图标底色、卡片 hover/pressed、页面边距等资源；检查 Light/Dark，不复制参考仓库整份色表。
  5. 插件管理页只合并不丢失功能的间距/状态反馈优化，保留平台错误、卸载确认、版本和操作按钮。
  6. 如需要 code-behind，仅限尺寸计算和纯视图行为；导航业务仍放 ViewModel。
- **Test Requirements**：
  - `rule`：XAML 编译通过，新增绑定均有 `x:DataType`，无不存在的 DynamicResource 被静态检查发现。证据：构建与诊断。
  - `rubric`：按 AC-3 的 0–4 标准评估四个宽度、明暗主题和主要页面，阈值 3。证据：实际运行截图/窗口检查；若无法自动截图，记录人工可复核的具体检查步骤和结果。
  - `rule`：插件管理现有安装/卸载/启用/禁用/错误展示控件和命令未被删除。证据：最终 diff 对照。
- **Completion Evidence**：
  - XAML 与 Release 构建通过，绑定保留 `x:DataType`；首页卡片、组标题/计数、Hero、空状态、导航间距/选中指示条和语义画刷已合并，未新增业务硬编码颜色。
  - Rubric 自评 **3/4**：Debug 实际窗口检查 1600/1024/768/480 四宽度，宽屏正常，窄窗图标导航与 480px Overlay/遮罩可用；浅色 Hero 对比问题已修复并重启确认。最终隔离 Debug 截图再次确认 1196px 中文首页、Hero、空状态和导航正常。
  - 限制：未保存四宽度截图，hover/pressed 与所有插件管理交互未逐项复测；Release 自动化仅确认进程、窗口渲染与 Console，关闭停在既有确认对话框，未点击“Yes”。原生 WebView 内容未完成 UI 实测。
  - 最终 diff 未删除插件管理的安装/卸载/启停/错误控件或命令，未复制参考仓库品牌/业务页。

## Task 6: 强化 Web 会话注册与授权

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 1（可与 Task 4/5 并行）
- **Maps to AC**: AC-9、AC-11
- **涉及文件**：
  - 将 `WebHostService` 内部 `WebSession` 抽出为可测试的 `WebSessionRegistry`/`WebSession` 实现。
  - `WebHostService.cs`、`WebPluginView.axaml.cs`
  - 新增 `tests/LYBox.Tests/Web/WebSessionRegistryTests.cs`。
- **实施内容**：
  1. 保持 `CreateSession(string pluginId)` 可用，增加可选 pageId、allowedOrigins、文档生命周期 token 和有效期；默认有效期与参考一致（8 小时）或明确更短的安全值。
  2. 使用锁/线程安全字典处理创建、过期、撤销竞态；取消回调异常隔离；按插件撤销。
  3. Origin 校验先解析 URI，仅允许 loopback/显式开发来源；保留现有 `_allowedOrigins` 与 `LYBOX_DEV_ORIGINS`。无 Origin 的 WebView 原生请求继续由文档 token 保护。
  4. 页面重建/卸载调用精确撤销；关闭时释放 timer 和所有会话。授权失败不暴露已注册命令。
- **Test Requirements**：
  - `rule`：合法 token、插件不匹配、过期、主动撤销、按插件撤销和生命周期取消的授权结果符合预期。证据：单元测试。
  - `rule`：非 loopback 非法 Origin、相似主机名和非法 URI 不能绕过白名单；现有开发 Origin 可通过。证据：测试。
  - `rule`：重复 Dispose/撤销幂等且不抛异常。证据：测试。
- **Completion Evidence**：
  - `WebSessionRegistry` 实现 8 小时默认有效期、随机 token、插件/page/origin 绑定、生命周期取消、过期清理、按插件撤销和幂等 Dispose；`WebSessionRegistryTests` 覆盖合法/非法 Origin、相似主机、非法 URI、过期、撤销、插件不匹配与生命周期竞态。
  - `WebHostService` 仅在授权后分发 RPC；`WebPluginView` 在重建/卸载时撤销页面会话，服务关闭撤销全部会话并释放 timer。
  - 最终 161 项 C# 测试通过；原生 WebView 中的实际 token 过期/页面重建交互未做 UI 自动化，限制由 Task 9/Review 记录。

## Task 7: 实现 RPC 调用级取消与超时传播

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 6
- **Maps to AC**: AC-8、AC-11
- **涉及文件**：
  - 新增 `src/Plugin/LYBox.Plugin.Shared.Web/Rpc/WebRpcCallTracker.cs`（放在实际 Web RPC 命名空间，避免循环依赖）。
  - 修改 `WebViewIpcHost.cs`、`WebHostService.cs`。
  - 修改 `Rpc/Assets/ipc.js`、`Assets/lybox-plugin-sdk.js` 与必要的 `.d.ts`。
  - 新增/扩展 `tests/LYBox.Tests/Web/*Rpc*`；如有 Node 测试设施，增加 `tests/WebSdk` 对应测试，否则使用现有 JS 测试方式。
- **实施内容**：
  1. CallTracker 以文档版本 + 调用 ID 为键，链接文档 lifetime；`TryBegin` 拒绝重复活动 ID，调用结束自动移除；支持精确 Cancel 和 CancelAll。
  2. WebView 增加取消控制消息，校验当前文档、插件和调用 ID；ResetDocument/Dispose 先 CancelAll，再替换文档生命周期。
  3. JS timeout/AbortSignal 触发时发送取消；HTTP 请求把 `RequestAborted` 和取消请求映射到同一调用；超时仍由现有 SDK 结构化错误表达。
  4. 旧文档结果在 resolve 前再次校验文档版本和调用 token；不得取消同名的新文档调用。
  5. 保持旧版前端消息兼容：没有取消字段的普通调用仍按原协议执行。
- **Test Requirements**：
  - `rule`：重复 ID、精确取消、CancelAll、调用完成后移除、跨文档同 ID 五类行为通过。证据：CallTracker 测试。
  - `rule`：被取消的处理器收到关联 CancellationToken，旧响应不调用脚本回推；新文档同 ID 不受影响。证据：WebViewIpcHost 可测试传输假实现。
  - `rule`：JS 中止/超时只取消对应 Promise 与消息，不影响其他并发调用。证据：JS 测试或浏览器 mock 验证。
- **Completion Evidence**：
  - `WebRpcCallTracker` 以文档版本+调用 ID 跟踪活动调用，支持精确取消、文档取消、全部取消和完成释放；`WebViewIpcHost` 接收 `K` 消息，在 Reset/Dispose 时取消旧文档，并在回推前校验文档和调用状态。
  - `ipc.js` 为每次调用创建 AbortController，timeout/外部 signal 拒绝对应 Promise 并发送精确 `K`；已中止 signal 不发送 `C` 或 `K`。HTTP abort 通过 `RequestAborted` 链接处理器；SDK 新增 `rpcWithOptions` 及 timeout/signal 类型，旧 `rpc` 保持兼容。
  - `WebRpcCallTrackerTests`、`WebViewIpcHostTests`（精确取消、Reset 后同 ID）、`WebHostServiceTests`（请求中止）通过；Node `node --test tests/WebSdk/*.test.mjs` **7/7** 通过，含并发精确取消、已中止 signal 和 SDK 参数转发。
  - 未在真实原生 WebView 中点击验证取消时序，仅验证可测试传输、JS VM 与 HTTP Kestrel 路径。

## Task 8: 共享 .NET 运行时发布 staging

- **Status**: completed
- **Priority**: medium
- **Depends On**: Task 1（可与功能任务并行）
- **Maps to AC**: AC-10、AC-11
- **涉及文件**：
  - 新增 `build/SharedRuntime.targets`。
  - 修改 `build/build.cs` 的 `PackBin`/发布参数，必要时修改 `src/App/LYBox.Launcher.Console/LYBox.Launcher.Console.csproj` 以提供 staging target。
  - 核对 `.github/workflows/release-host.yml` 的打包假设；仅在目录约定变化时定点修改。
- **实施内容**：
  1. 参考 `StageToolboxRuntime`，只复制 Microsoft.NETCore.App 与 Microsoft.AspNetCore.App 实际使用的 runtime pack 到一份 `shared/`，hostfxr 放到 `host/fxr/`。
  2. 自包含模式改为“框架依赖启动器 + AppHostRelativeDotNet 指向共享根 + 共用运行时”，避免两个启动器各带完整运行时。
  3. 保留现有 `ApplyReleaseLayout`：根目录启动器、依赖 `bin/`、apphost 改写和 macOS 签名步骤；确定 `AppHostRelativeDotNet` 相对路径的基准并在当前 Windows 实测。
  4. 非自包含模式不复制运行时；RID 未指定或还原失败时给出明确错误，不静默生成无法启动的包。
- **Test Requirements**：
  - `rule`：当前 win-x64 自包含发布成功，根启动器和 `bin/` 存在，`shared/` 只有一份框架，console 可执行无 UI 命令。证据：命令输出、目录清单和退出码。
  - `rule`：框架依赖发布参数仍有效，不强制复制运行时。证据：构建验证。
  - `rule`：CI 六平台命令路径与 zip 保留可执行位的步骤未被破坏；无法本地验证的平台明确标记为 CI 待验证。证据：workflow diff 与静态检查。
- **Completion Evidence**：
  - 新增 `SharedRuntime.targets`，仅复制 NETCore/App 与 AspNetCore/App 的运行时到一份 `shared/`，hostfxr 到 `host/fxr/`；共享模式发布为框架依赖、`AppHostDotNetSearch=AppRelative`、`AppHostRelativeDotNet=..`、`UseSatoriGC=false`。
  - 两个启动器改为独立 staging 发布后合并到最终目录，避免 Console 项目引用增量清理 Desktop apphost；最终目录每次干净重建。
  - 实测 `.\build.ps1 --build=bin --configuration=Release --runtime-identifier=win-x64 --self-contained=true` 成功，两个根 apphost、两个 `bin/*.dll`、`host/fxr/10.0.15/hostfxr.dll` 和两个 `shared/*/10.0.15` 均存在；runtimeconfig 声明 NETCore/AspNetCore 框架，根 Console `--help` 与 `plugins list` 退出 0。
  - `--self-contained=false` 也发布成功，无根 `shared/`、`host/`，根 Console `--version` 输出 2.4.0+2fa1d45…；显式 false 与 Satori 关闭已传递。
  - 仅静态核对六平台 workflow：项目/RID/zip 路径未变，macOS Info-ZIP 与 zipinfo 可执行位步骤保留；Linux/macOS 未实际发布或运行，AC-10 的跨平台部分仍需 CI/真机证据。

## Task 9: 全量回归、路径文档核对与交付

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 3、Task 5、Task 7、Task 8
- **Maps to AC**: AC-1 至 AC-12
- **涉及文件**：仅修复验证发现的问题；如需更新现有 `README.md`、`AGENTS.md` 或 `docs/` 中已过时的数据目录说明，可做定点修改，不新建文档。
- **实施内容**：
  1. 运行受影响项目构建、现有测试与新增测试；检查 XAML 编译和资源键。
  2. 使用临时 `LYBOX_DATA_ROOT` 启动桌面/控制台，验证插件发现、首页、设置、Web 插件（有可用产物时）和关闭流程；不得使用真实用户数据做迁移实验。
  3. 检查最终 diff，确认没有参考仓库品牌、无关依赖升级、测试插件进入宿主或大规模格式化。
  4. 记录未验证的平台/WebView 后端限制，供独立 Review 复核。
- **Test Requirements**：
  - `rule`：`dotnet test tests/LYBox.Tests/LYBox.Tests.csproj` 全部通过；受影响项目无新增编译错误。证据：完整测试输出。
  - `rule`：在临时数据根下完成启动/关键页面检查，退出后无残留后台 WebHost/Vite 进程。证据：运行日志和进程检查。
  - `rubric`：AC-3 与 AC-12 均达到阈值 3 以上，每项附具体证据。证据：检查记录与 diff 摘要。
- **Completion Evidence**：
  - 最终 `dotnet test tests/LYBox.Tests/LYBox.Tests.csproj --no-restore -p:UseSharedCompilation=false`：**161/161 通过、0 失败、0 跳过**；Node **7/7**；`git diff --check` 通过；Release 自包含与框架依赖发布均成功。
  - 使用 `LYBOX_DATA_ROOT=%TEMP%\lybox-*` 启动 Desktop/Console。Console 插件发现与帮助/版本通过；Debug 最终截图确认首页正常渲染。早期一次未隔离 `LOCALAPPDATA` 的 Console 冒烟对临时目标合并了真实旧用户库的**副本**，源库保留且未删除/移动；后续通过临时用户目录或无旧库环境避免再次读取。
  - 关闭自动化调用 `CloseMainWindow`/`WM_CLOSE` 后进程未退出；代码与截图证据表明主窗口关闭会先显示既有 Yes/No 退出确认，未自动点击确认。未发现残留测试 Desktop/Console 进程，未启动 Vite。
  - Rubric：AC-3 **3/4**（理由同 Task 5）；AC-12 **4/4**（保留既有导航、搜索、最近访问、设置与插件管理，未引入参考品牌/业务系统或无关依赖升级）。
  - 已定点更新 `README.md`、`AGENTS.md`、`docs/USAGE.md`、`docs/Plugin-Upgrade-Evaluation.md` 的 DataRoot、便携模式和插件目录说明。最终范围无测试 fake 进入宿主；未执行 git merge、commit 或 push。
  - 未验证：Linux/macOS 实际共享运行时、原生 WebView 页面/RPC 点击、所有插件管理交互和关闭确认的端到端点击。

## 独立 Review 问题队列

Review 发现的问题将在此追加为 `## Issue R1: ...`，每项包含 Status、Priority、Depends On、Maps to AC、修复要求、Test Requirements 和 Completion Evidence；修复完成后才能开始新一轮独立 Review。

## Issue R1: 插件迁移失败后重启无法重试

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 3
- **Maps to AC**: AC-7、FR-5.5、Task 3.5
- **修复要求**：迁移失败时当前会话仍可显示内存 `Error`，但 manifest 必须持久化为可发现的 `Installed`（或提供等价显式重试路径）；不得被后续发现/启用条件卡死。初始化失败的既有 `Error` 持久化行为保持不变。
- **Test Requirements**：使用测试 fake 经 `PluginLoader.InitializeAllPluginsAsync`/`LoadPluginAsync` 验证首次迁移失败后清单为 `Installed`、原数据保留；新 loader 重启后再次执行并成功。证据：宿主级回归测试。
- **Completion Evidence**：
  - 两个加载入口均用 `duringDataMigration` 精确区分迁移阶段；失败时内存为 `Error`，磁盘写 `Installed` + 诊断 `errorMessage`。迁移成功后的初始化异常仍持久化 `Error`。
  - manifest 新增可选 `errorMessage` 读写；启动时仅把 `Plugin data migration failed:` 前缀的旧 `Error` 恢复为 `Installed`，其他错误不受影响。
  - `Loader_persists_retryable_migration_state_and_merges_legacy_snapshot_once` 经真实 `InitializeAllPluginsAsync` 验证首次失败、磁盘 `Installed`、原数据保留、新 loader 重启后初始化成功；`Initialization_failure_after_successful_migration_remains_error` 与 `Only_legacy_migration_errors_are_restored_to_retryable_installed_state` 覆盖错误分类。
  - 修复了测试中发现的 runner/manifest/DataDirectory 使用默认根问题，loader 的迁移、卸载清理和目录补齐均使用可注入 `ApplicationPaths`；测试 fake 仅位于测试程序集。

## Issue R2: 旧插件快照的 MergeDataAsync 未接入生产路径

- **Status**: completed
- **Priority**: high
- **Depends On**: Task 2、Task 3
- **Maps to AC**: AC-6、AC-7、FR-4.5、FR-5.3
- **修复要求**：从已知旧用户/程序数据根发现当前 PluginId 的旧目录，在受信边界内传给迁移 runner；每个旧来源独立升级并调用 `MergeDataAsync`，保留来源、防止重复合并，且不得把当前 DataRoot 或目标目录当旧来源。已完整复制到目标且无差异的来源可跳过，避免重复合并。
- **Test Requirements**：验证多个/冲突旧来源的发现、来源路径排除、合并调用与幂等；增加经 `PluginLoader` 的宿主级测试，而非只直接测试 runner。证据：临时目录测试与全量回归。
- **Completion Evidence**：
  - `ApplicationDataMigration.GetLegacyPluginDataDirectories` 从旧用户根、旧 AppBase/LauncherRoot 的根级、`config/` 与 `Data/config/` 布局发现当前 PluginId 快照；去重、校验 reparse point，排除当前插件目标及位于当前 DataRoot 内的候选。即使 DataRoot 嵌在旧用户根内也不会漏掉同级旧快照。
  - 两个 loader 初始化入口均把旧目录列表传给 `PluginDataMigrationRunner`。每个来源独立复制、按自身版本升级并调用 `MergeDataAsync`；全部成功后以完整路径 SHA-256 记录 `MergedLegacySources`，来源保留。失败不写完成标记，下次完整重试。
  - 与目标逐文件 SHA-256 相同的来源（忽略版本标记）视为宿主文件迁移已完整复制，不重复调用合并；冲突/缺失来源仍交给插件合并。
  - `Multiple_legacy_sources_merge_once_and_failed_merge_can_retry`、`Loader_persists_retryable_migration_state_and_merges_legacy_snapshot_once` 和 `Legacy_plugin_snapshots_are_discovered_without_including_current_data_root` 覆盖多来源、失败重试、幂等、真实 loader 接线、当前根排除与嵌套 DataRoot。
  - 测试误写的 `%LOCALAPPDATA%\LYBox\P1` 已确认仅含本次测试文件并删除；未触碰真实数据库或其他原有数据。

## Issue R3: 迁移准备阶段异常仍被归类为初始化 Error

- **Status**: completed
- **Priority**: high
- **Depends On**: R1
- **Maps to AC**: AC-7
- **修复要求**：两个初始化入口中，凡进入数据迁移阶段后发生的所有异常均按可重试迁移失败处理，包括参数、版本、归属、目录名、reparse/IO 与锁/恢复异常；不得依赖异常文本。初始化阶段异常仍持久化 `Error`。
- **Test Requirements**：覆盖非法自定义目录名、过新版本及至少一种路径/IO 异常；验证内存/磁盘状态与重启重试。证据：宿主级回归。
- **Completion Evidence**：
  - `InitializeAllPluginsAsync` 与 `LoadPluginAsync` 均在调用 `MigratePluginDataAsync` 前置 `duringDataMigration=true`，catch 仅按该阶段布尔值分类；不再匹配 `InvalidDataException` 或消息文本。
  - `All_pre_execution_migration_errors_are_retryable_not_initialization_errors` 经真实 manifest/受信安装边界覆盖非法 `DataDirectoryName`、高版本 marker 和目标路径为普通文件三种场景，断言内存与磁盘均为 `Plugin data migration failed`、磁盘状态 `Installed`；既有初始化失败测试继续保证普通初始化异常为 `Error`。
  - runner 入口统一校验 PluginId 与 DataDirectoryName，并显式拒绝“目标为文件”；manifest 目录补齐阶段的异常也保存为可重试迁移错误，初始化选择允许带该诊断的 Installed 记录。锁等待取消、日志/恢复异常均位于同一迁移阶段。

## Issue R4: 保留 PluginId 的卸载清理可能删除宿主目录

- **Status**: completed
- **Priority**: critical
- **Depends On**: Task 1、R1
- **Maps to AC**: AC-7、AC-11
- **修复要求**：统一数据目录保留名；Provider、runner、旧目录发现、补齐和卸载使用相同边界。删除前再次断言目标为 DataRoot 的单个直接子目录，且不等于/不包含插件安装根、日志、迁移、AppBase 等受保护目标。
- **Test Requirements**：构造 `plugins`、`logs` 等保留 PluginId 的 PendingUninstall manifest，验证插件根、兄弟插件和日志文件不被删除。证据：真实 loader 启动处理。
- **Completion Evidence**：
  - `PluginPathValidator.ValidateDataDirectoryName` 统一拒绝 `.` 开头、路径分隔符、Windows 设备名及 `Host/plugins/logs/.migration/shared/host/bin/data`；插件安装目录仍只使用路径穿越校验，避免误伤合法安装文件夹。
  - Provider、runner、旧快照发现、loader 目录补齐/卸载均使用 host-data 校验。卸载删除前 `AssertSafeDataDirectoryForDeletion` 再次检查直接子目录关系以及 DataRoot、PluginsDirectory、LogsDirectory、`.migration`、AppBase；只有目标等于或包含受保护路径时拒绝，避免误拒嵌套在程序目录内的显式 DataRoot。
  - `Reserved_plugin_id_cannot_delete_plugins_or_logs_on_uninstall` 通过两个真实 PendingUninstall 清单验证 `plugins/`、`logs/`、兄弟插件及日志内容均保留；待卸载插件自身目录的既有删除行为不变。

## Issue R5: 错误要求 DataDirectoryName 与 PluginId 相同

- **Status**: completed
- **Priority**: high
- **Depends On**: R2、R4
- **Maps to AC**: AC-7
- **修复要求**：允许插件自主声明通过安全/保留名校验的目录名；marker 继续绑定 PluginId。旧快照发现同时考虑自定义目录和历史 PluginId 目录；更新公共接口注释。
- **Test Requirements**：合法自定义目录完成升级/合并；非法名拒绝；marker 归属不被放宽。证据：runner 与旧来源发现测试。
- **Completion Evidence**：
  - 删除目录名与 PluginId 相等限制，目标使用 `migration.DataDirectoryName`；版本 marker 仍写入并校验 PluginId。
  - `IPluginDataMigration` XML 注释改为“可安全自定义”，同时明确禁止路径分隔符、点开头和保留名。
  - `ApplicationDataMigration.GetLegacyPluginDataDirectories(pluginId, dataDirectoryName)` 同时发现自定义名与历史 PluginId 根级目录，并对 `config/`、`Data/config/` 使用对应名称；`Custom_safe_data_directory_is_supported_and_legacy_id_directory_is_also_considered` 验证两个旧来源均合并到 CustomData，且未创建 DataRoot/P1。

## Issue R6: 插件迁移缺少跨进程互斥与崩溃恢复

- **Status**: completed
- **Priority**: high
- **Depends On**: R4、R5
- **Maps to AC**: AC-7
- **修复要求**：每插件跨进程锁；持久化 target/staging/previous 与是否存在旧 target 的恢复日志；启动时可判定地恢复未提交、两次移动之间和已提交状态。异常/无法判定时保留唯一副本，不盲目删除。
- **Test Requirements**：并发 runner 验证互斥；构造遗留 journal/目录覆盖 target 缺失+previous、target+staging、已提交 target+previous；不声称真实进程崩溃已注入。证据：临时目录状态机测试与全量回归。
- **Completion Evidence**：
  - 锁位于 `DataRoot/.migration/locks/{safePluginId}.lock`，`FileShare.None` 非阻塞尝试并以 75ms 异步退避等待，响应取消；桌面与 Console 的并发迁移因此按插件串行，不同插件使用不同锁。
  - 每插件 journal 位于 `.migration/plugin-{safeId}-commit.json`，记录完整 target/staging/previous、PluginId 与 TargetExisted；路径必须位于 DataRoot 且文件名前缀匹配，避免篡改日志驱动越界移动。
  - 恢复：staging 存在且 target 缺失时完成移动；已有旧 target 时丢弃未提交 staging 并保留原目录；target 已存在且 staging 缺失、previous 存在时确认提交并清理 previous；target 与 previous 均缺失时停止。首次创建的重复目录等不可判定状态保留并报人工恢复，不删除唯一副本。
  - 运行时移动失败会尝试把 previous 移回 target；回滚失败保留 staging 和 journal，不再由 finally 删除。
  - `Plugin_migrations_are_serialized_across_concurrent_runners` 使用暂停的升级回调验证第二个任务等待；`Pending_commit_recovers_between_moves_and_completed_target` 与 `Pending_journal_before_first_time_commit_discards_only_staging_copy` 覆盖替换中断、已提交备份和未提交副本。未进行真实进程强杀/断电测试，结论限于遗留目录状态构造与文件锁行为。

## Issue R7: 重试成功后旧 errorMessage 未清除

- **Status**: completed
- **Priority**: medium
- **Depends On**: R1
- **Maps to AC**: AC-7
- **修复要求**：发现恢复和初始化成功时清空 ErrorMessage，并持久化移除可选 errorMessage；不得在测试种子阶段意外清掉待验证的旧诊断。
- **Test Requirements**：首次迁移失败→重启成功→manifest 无 errorMessage；两个初始化入口成功路径均检查。证据：宿主级测试。
- **Completion Evidence**：
  - 发现成功使用 `WithState(Loaded, null)`；测试种子仅改变 State、保留旧错误，以便覆盖真实恢复场景。
  - `InitializeAllPluginsAsync` 与 `LoadPluginAsync` 成功后若存在旧 ErrorMessage，则清空并保存 manifest；`PluginManifest` 的可选字段序列化会移除空错误。
  - `Successful_retry_clears_persisted_migration_error` 从磁盘旧迁移 Error 启动，验证初始化后内存无错误、状态 Loaded、manifest 为 Loaded 且不存在 errorMessage。

## Issue R8: WebView2 用户数据未跟随 DataRoot

- **Status**: completed
- **Priority**: medium
- **Depends On**: Task 1
- **Maps to AC**: AC-7、AC-10
- **修复要求**：Shared.Web 不引用 Layout.Core，使用 Shared 的统一 DataRoot；首选 `DataRoot/WebView2`，回退路径也不得重新引入独立 LOCALAPPDATA 根。验证路径解析而不实际启动 WebView2。
- **Test Requirements**：临时 `LYBOX_DATA_ROOT` 下调用内部解析器，断言目录与创建行为；恢复环境变量且测试不并行修改。证据：路径单元测试。
- **Completion Evidence**：
  - `WebPluginView.ResolveUserDataFolder` 首选 `PathsReport.ResolveHostDataRoot()/WebView2`，仅在该目录不可创建时回退 `%TEMP%/LYBox-WebView2`；不再优先写 `%LOCALAPPDATA%/LYBox/WebView2`。
  - `WebView2_user_data_uses_current_data_root` 在 `[NotInParallel]` 测试中临时设置并恢复 `LYBOX_DATA_ROOT`，验证完整路径和目录创建；未启动真实 WebView2 运行时。
  - `ApplicationDataMigration` 继续忽略 WebView2 目录，不将其作为旧宿主配置复制。

## Issue R9: config/WebView2 未纳入保留与删除保护

- **Status**: completed
- **Priority**: critical
- **Depends On**: R4、R8
- **Maps to AC**: AC-7、AC-11
- **修复要求**：将 `config`、`WebView2` 加入统一保留名，并在卸载删除断言中作为受保护路径；真实 PendingUninstall 清单不得删除这些宿主目录。
- **Test Requirements**：在 R4 卸载测试中追加两个恶意 PluginId，分别验证 config 设置文件和 WebView2 数据保留。
- **Completion Evidence**：
  - `ReservedDataDirectoryNames` 新增 `config`、`WebView2`；`AssertSafeDataDirectoryForDeletion` 的 protectedPaths 同步加入两者，形成名称校验与完整路径断言双层保护。
  - `Reserved_plugin_id_cannot_delete_plugins_or_logs_on_uninstall` 现覆盖 `plugins`、`logs`、`config`、`WebView2` 四个真实清单，断言插件根、兄弟插件、日志、config/settings.json 与 WebView2/browser-data.bin 均保留。

## Issue R10: 持久锁路径错误导致无限等待

- **Status**: completed
- **Priority**: high
- **Depends On**: R6
- **Maps to AC**: AC-7
- **修复要求**：只有共享/文件锁冲突才异步退避；路径为目录、持续 IO、拒绝访问等立即抛出并进入迁移失败处理，不得无 CancellationToken 时永久卡住初始化。
- **Test Requirements**：将锁路径创建为目录，验证迁移在有限时间内抛出而非等待；既有并发锁测试继续验证真正占用时的等待。
- **Completion Evidence**：
  - `AcquirePluginLockAsync` 仅捕获满足 Win32 32/33 或 Unix EAGAIN 的 `IOException`；其他 `IOException` 与 `UnauthorizedAccessException` 直接传播，由 loader 按迁移阶段记录可重试错误。
  - `Persistent_lock_path_error_fails_instead_of_waiting_forever` 把 `P1.lock` 建成目录，以 `Task.WhenAny + 10s` 断言任务完成，并确认 `UnauthorizedAccessException`；`Plugin_migrations_are_serialized_across_concurrent_runners` 仍验证真实共享冲突会等待。

## Issue R11: 自定义目录名漏查旧 config/PluginId 布局

- **Status**: completed
- **Priority**: major
- **Depends On**: R5
- **Maps to AC**: AC-6、AC-7
- **修复要求**：当 DataDirectoryName 与 PluginId 不同，旧来源发现必须对两个名称分别检查根级、`config/`，以及程序目录的 `Data/config/`，并继续去重、排除当前目标和当前 DataRoot。
- **Test Requirements**：旧 `config/P1` 与根级 P1/CustomData 同时存在时，均合并到 CustomData。
- **Completion Evidence**：
  - `GetLegacyPluginDataDirectories` 先构造去重后的 legacyNames，再为每个名称生成根级与 `config/` 候选；程序数据根额外检查 `Data/config/`。原有目标/DataRoot 排除、reparse 校验与去重保持不变。
  - `Custom_safe_data_directory_is_supported_and_legacy_id_directory_is_also_considered` 新增旧 `config/P1/legacy-config.txt`，断言该文件与根级 P1、CustomData 来源一并合并。
  - R12 进一步允许自定义改名时合并当前 DataRoot 内的旧 PluginId 目录，但 runner 只放行 DataRoot 直接子级且名称等于 PluginId 的旧目录；新目标、临时目录、其他兄弟目录与嵌套路径仍排除。

## Advisory A1: 数据库较新值的粒度与正向证据

- **Status**: completed
- **Priority**: low
- **Depends On**: Task 2
- **Maps to AC**: AC-5
- **说明**：现有实现按每个数据库主文件及 `-wal/-shm/-journal` 的最大 LastWriteTime 排序，后遍历的同 Key 设置覆盖先前者；不存在逐 SettingItem 时间戳。
- **Completion Evidence**：新增 `Newer_source_database_value_overrides_older_target_value`，显式将 target/source 时间设为旧/新，验证 source 的 RawValue 覆盖 target 且来源保留；既有反向测试验证较新 target 获胜。文档与 Review 均保留“数据库文件级新旧，而非逐行时间戳”的限制说明。

## Issue R12: 自定义目录未贯通运行期 Provider、PluginInfo、重启与卸载

- **Status**: completed
- **Priority**: high
- **Depends On**: R5、R11
- **Maps to AC**: AC-7、AC-11
- **修复要求**：迁移目标的安全目录名必须同步到 `PluginInfo.DataDirectory`、标准 `IPluginDataDirectoryProvider`、重启后的 manifest 与 PendingUninstall 清理；桌面和 CLI 共用同一映射。从默认 PluginId 改为自定义名时，当前 DataRoot 内既有 PluginId 数据应可一次性合并，且不得误合并其他插件/临时目录。
- **Test Requirements**：真实 manifest loader 完成初始化后，断言 PluginInfo 与 provider 均指向 CustomData、旧当前数据已复制、manifest 持久化；重启仍恢复；PendingUninstall 删除 CustomData。证据：宿主级端到端测试与桌面/CLI DI 编译。
- **Completion Evidence**：
  - 新增 `PluginDataDirectoryMap`，只接受通过安全/保留校验的目录名；`PluginDataDirectoryProvider` 注入该映射，未知 PluginId 仍默认同名目录。`ServiceCollectionExtensions` 使用 `TryAddSingleton`，桌面在初始化后注册同一实例，CLI 在创建 transient loader 前注册同一实例。
  - `MigratePluginDataAsync` 成功后注册目录名并更新 entry 的 `DataDirectory`/`DataDirectoryName`；manifest 以宿主运行期键 `dataDirectoryName` 持久化，发现时恢复。`PluginInfo`/`PluginManifest` 新增对应可空属性，JSON 空值移除，不覆盖作者构建期身份字段。
  - 卸载优先使用 manifest 的已验证 `dataDirectoryName`，缺省回退 PluginId；仍经过 R4/R9 的直接子目录和受保护路径断言。
  - `ApplicationDataMigration` 与 runner 对“当前 DataRoot 内旧 PluginId → 新 CustomData”的改名场景精确放行；只允许 DataRoot 直接子级且名称等于 PluginId 的旧目录，新 target、点开头临时目录、其他插件和嵌套路径继续排除。旧目录只读取/复制，不删除。
  - `Custom_directory_flows_to_plugin_info_provider_restart_and_uninstall` 覆盖旧 `data/P1/existing-state.txt` 合并到 CustomData、PluginInfo、provider、manifest、重启恢复及最终卸载清理。最终 C# **177/177**、Node **7/7**、`git diff --check` 通过。
