# LYBox SDK 3.0 架构设计

> **SDK 3.0 设计基线已定稿，暂不实施。** 现有插件开发请参照 [2.x API 参考](Plugin-API-Reference.md)。

SDK 3.0 的重构范围包括 SDK 和宿主接入层，保留插件发现、程序集隔离、安装升级、数据迁移与优雅退出。插件作者只维护一个 C# 入口，按需添加原生页面、Web 页面和 CLI 命令。

- [公共 API 与开发示例](Plugin-SDK-3.0-API.md) 展示插件作者需要编写的代码，以及宿主、插件和生成器各自负责的行为。
- [双仓库迁移、验收与回退](Plugin-SDK-3.0-Migration.md) 列出七个阶段、试点项目、回归标准和停止发布的条件。

## 已确认的边界

- **全面重构，均衡考虑开发体验、可维护性与运行效率。** 评估同一个方案在三方面的收益与代价，性能结论以测量为准。
- **允许打破兼容性，统一迁移现有插件。** 可以修改源码、公共 API、包结构、清单和生成器，并重新打包发布。新版宿主无需直接运行旧 ZIP。是否重写某个模块取决于实际收益。
- **Web 插件必须提供 C# 后端，开发者无需编写 Avalonia 界面。** 宿主负责 WebView 的创建、导航和释放，插件交付后端 DLL 与前端资源。仅含静态文件的插件不在本次范围内。
- **同一插件可以组合原生页面、Web 页面和 CLI 命令。** 每个独立页面选择一种呈现方式。仅 Web 页面无需 Avalonia，包含原生页时才引入原生 UI 依赖。保留一个插件 ID、一套安装与启停状态。
- **SDK 负责 Web 页面状态保存与恢复。** 插件选择可恢复的内容。切换页面时允许释放 WebView，返回时能恢复已保存的内容，无需让原页面一直运行。
- **页面状态默认保存在内存，按页显式开启持久化。** 两种模式都支持切页恢复。重启 LYBox 后仅恢复开启持久化的页面状态。
- **安装状态重启生效。** 启动时一次性加载插件。启用、禁用、升级和卸载沿用现有状态机，DLL 被锁定时拒绝覆盖。页面释放与前端热刷新不触发插件重载。

## 现状与重构理由

静态核查基于宿主 `633ad2f` 和相邻 `LYBox.Plugins` 的 `4d3283f` 加本地改动。宿主版本见 [version.props](../version.props#L16)。插件数量以 `LYBox.Plugins/Plugins.slnx:3–17` 为准，15 个项目中有 3 个 Web 项目。两个脚手架位于插件仓库的 `templates/`，另行验收。性能变化尚待测量。

| 当前实现与依据 | 对开发和维护的影响 | 3.0 设计 |
|---|---|---|
| [IPlugin](../src/Plugin/LYBox.Plugin.Shared/IPlugin.cs#L34) 暴露 Avalonia 资源字典，[Shared 项目](../src/Plugin/LYBox.Plugin.Shared/LYBox.Plugin.Shared.csproj#L49) 引用 Ursa、EF Core、ProDataGrid | Web 后端也会接触桌面依赖 | 拆出不依赖 UI 的核心契约，原生资源由原生扩展处理 |
| [页面工厂](../src/Plugin/LYBox.Plugin.Generators/MetadataGenerator.cs#L273) 在 DI 查找后生成无参构造调用 | 已注册的 VM 仍要提供无参构造，见插件仓库 `DouyinHomeViewModel.cs:15–17,62–64` | 按构造参数生成工厂，单独诊断无法解析的依赖 |
| [绑定注册](../src/Plugin/LYBox.Plugin.Generators/MetadataGenerator.cs#L238) 与 [实例命令调用](../src/Plugin/LYBox.Plugin.Generators/RpcCommandGenerator.cs#L147) 使用的实例来源不同 | RPC 可能绕过 DI 管理的对象 | 从当前作用域解析并调用同一实例 |
| [构建目标](../src/Plugin/LYBox.Plugin.Shared/buildTransitive/LYBox.Plugin.Shared.targets#L244) 校验自定义入口，[WebView](../src/Plugin/LYBox.Plugin.Shared.Web/Web/WebPluginView.axaml.cs#L269) 仍导航至 `index.html` | 自定义入口可能通过构建却无法打开 | 清单、构建校验和导航使用同一个页面声明 |
| [事件推送](../src/Plugin/LYBox.Plugin.Shared.Web/Rpc/SseEventPusher.cs#L12) 按插件广播，[会话创建](../src/Plugin/LYBox.Plugin.Shared.Web/Web/WebPluginView.axaml.cs#L531) 未携带页面键 | 同一插件的多页无法区分定向通知 | 将页面和会话绑定，跨页广播需显式调用 |
| [CLI 宿主](../src/App/LYBox.Launcher.Console/PluginCliHost.cs#L125) 注册 Avalonia 与 Ursa 服务 | 纯命令行路径也有桌面服务依赖 | CLI 先读能力索引，仅初始化目标命令需要的后端及依赖 |
| 插件仓库 `build/build.cs:210–230,328–358` 允许沿用旧网页或补写缺少 Web 信息的清单 | 构建结果可能与源码不一致 | SDK 统一生成清单，发布包仅使用本次成功构建的资源 |

### 选型取舍

局部修补可快速解决入口和 RPC 实例问题，但无法独立解决公共契约对 Avalonia 的依赖。重写整个宿主则需要重新验证安装升级、迁移和退出顺序。目前没有证据表明这些机制妨碍能力组合。

采用中间方案的依据是 [PluginLoader 已在加载程序集后单独解析生成模块](../src/Layout/LYBox.Layout.Core/Services/PluginLoader.cs#L534)。可以在此接入新的契约和描述符。主要成本是两个仓库同步迁移，旧 ZIP 需要更新。

## SDK 包与宿主职责

| SDK 3.0 包 | 作者使用场景 | 约束 |
|---|---|---|
| `LYBox.Plugin.Core` | 元数据、生命周期、菜单数据、DI 与通用服务接口 | 不引用 UI 框架、数据库实现、命令行或 Web 运行时 |
| `LYBox.Plugin.Avalonia` | 原生视图、VM 工厂、资源字典 | 沿用 Fluent、编译绑定、ViewLocator 和菜单树 |
| `LYBox.Plugin.Web` | Web 页面声明、RPC、事件、文件对话框与状态契约 | WebView、窗口对象、Kestrel、IPC 传输和会话管理留在宿主 |
| `LYBox.Plugin.CommandLine` | 命令树、参数及输出约定 | CLI 无需创建桌面窗口或激活 Web 服务 |
| `LYBox.Plugin.Generators` | 增量生成模块、调用绑定与诊断 | 只在编译期使用，不随插件加载 |

普通 Web 项目只引用 Core、Web 和生成器。混合插件可以同时引用原生、Web 和 CLI 扩展。每个页面只有一种呈现方式，所有能力共用插件 ID、安装状态及配置。桌面进程内共享服务实例，另起 CLI 进程只能共享业务代码和允许跨进程使用的数据。

## 一次声明如何到达宿主

1. 项目文件声明身份、业务版本、最低 SDK 和资源根目录。代码声明页面、菜单、CLI 命令与 RPC，生成器检查同项目冲突。
2. 生成器输出一个模块和静态描述。构建目标导出客户端和完整清单，先生成前端依赖，再构建网页，最后检查暂存目录和 ZIP。
3. 启动时宿主先解析数据路径和旧目录迁移，再检查清单格式、版本、平台与依赖。通过检查后加载程序集，保留每插件独立的 `AssemblyLoadContext` 和共享契约转发。
4. 宿主收集服务，建立 DI 容器，完成初始化、设置和本地化注册。`IGeneratedPluginModule.Ui` 保持唯一 UI 注册入口。原生页使用视图工厂，Web 页由宿主按导航键创建容器。重复键须明确报错，防止后注册项悄悄覆盖。
5. 退出时取消页面请求，停止后台任务，调用 `ShutdownAsync()` 并释放容器。单独切走某页时保留插件级工作。

## 多页面与状态隔离

| 归属 | 身份 | 存续范围 |
|---|---|---|
| 插件 | `PluginId` | 共享服务、设置、下载等后台任务由插件生命周期管理 |
| 页面 | `PluginId + PageId` | 独立导航键和编辑快照，缓存淘汰后仍可恢复 |
| 会话 | 宿主签发的会话及文档代次 | 当前窗口、请求、订阅与 Channel，刷新或关闭时失效 |

例如，下载器保留原生任务页，新增的 Web 报表页可以复用任务服务。报表页仅用于说明设计。关闭报表页时，取消该页的统计请求和事件订阅，下载任务继续执行。UI 上下文从当前有效会话取得，不使用静态窗口引用。

宿主保留来源校验和令牌校验。WebView 与调试代理都绑定页面，禁止前端通过自报插件或页面标识更改作用域。共享命令按插件注册，页面命令还需匹配页面键。页面事件默认定向，任务进度可显式广播给同插件的活动会话。

导航缓存与编辑快照独立。现有 [导航缓存](../src/Layout/LYBox.Layout.Ursa/Services/NavigationService.cs#L120) 会淘汰页面，[WebView 脱离视觉树](../src/Plugin/LYBox.Plugin.Shared.Web/Web/WebPluginView.axaml.cs#L142) 时会撤销会话。因此应在编辑过程中更新快照，正常切页前提交未确认的改动。只恢复插件显式保存的字段，旧会话不可覆盖新状态。

## 版本、升级与验收

宿主、SDK 和前端沿用统一版本，插件业务版本独立。清单格式用 `manifestVersion`，业务数据沿用 [schemaVersion](../src/Plugin/LYBox.Plugin.Shared/buildTransitive/LYBox.Plugin.Shared.targets#L168)，页面快照用 `stateVersion`。变更页面快照格式不得触发业务数据迁移。

新版宿主应在执行插件代码前识别不兼容的旧包并提示升级。保留插件 ID、导航键、CLI 别名、设置和数据目录映射。先卸载会触发[数据清理](../src/Layout/LYBox.Layout.Core/Services/PluginLoader.cs#L1461)，升级必须支持保留原有数据。

验收时同时检查作者需维护的文件和字段、构建产物的一致性，以及冷启动、Web 首屏、连续切页内存、CLI 启动和 RPC 延迟。先验证最小 Web 插件，再迁移全部项目。测试与回退步骤见[实施计划](Plugin-SDK-3.0-Migration.md)。
