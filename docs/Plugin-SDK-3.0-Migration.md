# LYBox SDK 3.0 双仓库迁移、验收与回退计划

[架构设计](Plugin-SDK-3.0-Design.md) · [公共 API 与插件开发示例](Plugin-SDK-3.0-API.md)

> **SDK 3.0 设计基线已定稿，暂不实施。** 启动实施后，先用一个小插件验证新 SDK 到宿主的完整流程，再迁移 15 个项目和两个模板。各阶段的通过条件均须实际验证。

## 目录和工程职责

```text
LYBox\
  src\Plugin\
    LYBox.Plugin.Core\          元数据、生命周期、宿主服务抽象、构建目标
    LYBox.Plugin.Avalonia\      原生视图工厂与资源字典
    LYBox.Plugin.Web\           Web 页、RPC、事件与状态契约
    LYBox.Plugin.CommandLine\   CLI 根命令和子命令注册
    LYBox.Plugin.Generators\    增量生成、编译诊断
  src\Layout\
    LYBox.Layout.Core\          插件目录、加载、迁移和共用运行服务
    LYBox.Layout.Ursa\          桌面导航、原生工厂、WebView 与窗口适配
  src\App\                     桌面与 CLI 启动、服务装配和退出
  tests\                        生成器、运行时和真实插件包验证
LYBox.Plugins\
  plugins\                      现有业务项目
  templates\                    原生与 Web 脚手架
  build\                        使用 SDK 产物构建与封装 ZIP
```

目录为建议布局。WebView、Kestrel、IPC 和内嵌前端运行时留在宿主侧，优先使用现有宿主工程承载。若依赖方向要求隔离，可另设宿主内部 Web 工程，不发布为插件依赖。Core 不反向引用任何可选能力。CLI 保留现有目标框架时，通过生成模块组合 Core，避免 netstandard2.1 项目引用 net10.0。

## 迁移顺序与验收

### 0　记录现状和兼容边界

确认两个仓库的提交和工作树改动，隔离现有开发内容。记录插件 ID、业务版本、最低 SDK、页面键、菜单树、CLI 别名、平台、数据目录映射、资源、设置和本地化。分别保存当前宿主、插件 ZIP 与测试数据副本。只在独立数据根目录做升级试验。

**通过条件**　以插件工作树 `Plugins.slnx:3–17` 为起点核对 Cake 发现结果和模板。区分当前已存在的构建问题与新引入的问题。固定设备、构建配置、测试输入和插件集合，取得冷启动、首屏、切换后内存、CLI 启动与 RPC 延迟的原始记录。

### 1　验证最小 Web 插件与公共接口

优先验证最容易失败的约束。让只有一个 C# 命令和一张静态页面的小插件使用候选 SDK，由真实宿主从 ZIP 发现、加载、显示菜单和页面，完成一次 RPC。沿用生成模块入口，再把渲染相关返回类型移出公共契约。先在测试工程或开发分支完成，避免让两套 SDK 长期并存。

**通过条件**　示例只有 C# 后端与前端资源，无 XAML、手写 VM 或窗口对象。检查 `project.assets.json`、生成代码、程序集引用及 ZIP，均无 Avalonia、Ursa 与 WebView 依赖。入口故意使用非 `index.html`，确认校验、打包和导航一致。失败先定位公共类型泄漏或构建依赖，暂停业务插件迁移。

### 2　统一生成、打包和版本检查

调整 `Core.slnx`、SDK 项目、`build/build.cs` 和跨仓库构建目标。生成器读取项目属性及特性，输出模块和静态描述。构建任务读取描述生成清单、CLI 索引、JS 与类型声明。统一 SDK 共享程序集清单，并同步 `PluginLoadContext` 的转发规则，防止加载两份契约程序集。

区分 `manifestVersion`、`schemaVersion` 和 `stateVersion`，分别控制清单格式、插件业务数据和页面快照。保留 `pluginId`、`assembly`、`minPluginSdkVersion`、平台、依赖及数据路径等字段。页面列表声明键、渲染方式和入口，CLI 索引独立可选。宿主仅更新状态等运行字段，保留作者声明。

Web 构建按后端编译、客户端导出、前端构建、隔离暂存、校验入口、封装 ZIP 的顺序进行。无前端编译步骤的静态项目直接复制声明的资源。取消生成缺失字段的备用清单和构建失败后复用旧资源的路径。开发模式允许 Vite，但发布必须验证本次产物。

**通过条件**　空输出目录首次构建成功，增量构建不残留已删除的页面或 RPC。错误入口、重复页面、缺失模块、同名 RPC、前端构建失败和旧版本清单均有可定位的错误。验证前端构建故意失败时不生成新 ZIP。现状见 `LYBox.Plugin.Shared.targets:166–171,242–267`、插件仓库 `build/build.cs:147–184,210–230,328–358`。

### 3　接入原生页面、DI 与 CLI

复用插件启动顺序、程序集隔离、服务定位器、ViewLocator、菜单树和本地化。宿主按生成模块分别激活桌面及 CLI 所需能力。处理原生页面的构造注入、缓存与释放，统一 CLI 入口和帮助。CLI 先检查索引再加载目标插件与依赖，避免触发 WebView、窗口或 Kestrel 初始化。

**通过条件**　用 DateTime 验证导航、资源和计时器回收，用 Downloader 验证带参构造、设置和后台任务跨页继续，用 HikCamera 验证原生页与 CLI 共存、帮助、参数、输出和退出码。用测试替身验证命令，不要求连接真实摄像头。另测仅 CLI 项目。验收关注 CLI 运行时不初始化桌面服务。独立发行包是否移除全部桌面 DLL 仍需单独评估。

### 4　完成 Web 会话、状态与混合页面

让宿主管理 WebView 和窗口服务，原生桥、HTTP 代理、SSE、Channel 与开发调试会话都绑定插件、页面和会话代次。公共命令可跨页复用，页面命令按页校验。事件默认定向，显式广播仅限同插件。实现两种状态模式和编辑时更新、正常离开前提交、恢复后再订阅。

**通过条件**　同一 ZIP 提供一个原生页、两个 Web 页和 CLI。两个页面允许各自使用同名局部命令，事件、文件选择器和状态互不串页。测试刷新、慢请求、断开、缓存淘汰、旧会话迟到回写和离开后无重复订阅。重启只还原持久状态。模拟写入失败、损坏、版本变化、清除和卸载。验证开发代理和 WebView 两条调用路径。

### 5　迁移全部项目和模板

- **Web 三项**　WebTemplate、ViteSample、Zitie。去掉原生容器和重复的插件 ID，保留自定义图标、推送开关、文本导入、PDF 与 PNG 导出、取消和打印流程。校验浏览器联调与发布资源。
- **原生与 CLI 三项**　DateTime、Downloader、HikCamera。复用前阶段的验证结果，保留所有旧导航键、CLI 别名、设置和本地化。混合功能由专用测试插件验证，不要求给真实下载器增加报表功能。
- **其余九项**　ButtonsInputs、DialogFeedbacks、LayoutDisplay、NavigationMenus、ProDataGrid、ScottPlot、BTSou、LogViewer、TDLSharp。核对第三方依赖归属、平台资源、图标、日志以及后台客户端退出。逐个记录迁移结果。
- **模板和文档**　更新插件仓库 `templates/plugin-template-aot`、`templates/web-plugin-vanilla`、调试配置、样例、开发指南和 SDK 相关技能。分别从模板生成新项目验证。模板目录名称不代表承诺提供新的 Native AOT 支持。

**通过条件**　15 份迁移清单逐项完成，插件原有功能、CLI 与资源一致，模板能被新开发者从干净环境使用。新插件不再引用旧 Shared 系列包。用改造前后的同类样例比较手写文件、重复字段和手工步骤。

### 6　候选发布验收与回退演练

先从宿主打出唯一版本的本地 SDK，再用本地 feed 还原插件。候选版本必须与嵌入式契约、前端 SDK 和实际还原包一致。核查 `version.props:16`、插件仓库 `version.props:13` 两处默认值，当前分别为 2.4.1 和 2.4.0-beta.3。各插件业务版本独立维护。

以下 PowerShell 命令用于未来的候选构建验证。先将 `$candidate` 设为本次唯一的 SDK 候选版本，并按仓库约定准备 Node.js。宿主脚本会清理部分旧构建产物，执行前须先隔离需要保留的基线包。

```powershell
# 在 LYBox 仓库根目录执行
if (-not $candidate) { throw '请先设置候选版本 $candidate' }
.\build.ps1 --build=bin --host-version=$candidate
if ($LASTEXITCODE -ne 0) { throw '宿主或 SDK 构建失败' }
$feed = (Resolve-Path .\artifacts\packages\sdk -ErrorAction Stop).Path
dotnet test tests/LYBox.Tests/LYBox.Tests.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw '宿主测试失败' }
$webTests = (Get-ChildItem .\tests\WebSdk -Filter '*.test.mjs' -File).FullName
if (-not $webTests) { throw '未找到 Web SDK 测试' }
node --test $webTests
if ($LASTEXITCODE -ne 0) { throw 'Web SDK 测试失败' }

Push-Location ..\LYBox.Plugins -ErrorAction Stop
try {
    .\build.ps1 --sdk-feed=local --sdk-feed-path=$feed --sdk-version=$candidate
    if ($LASTEXITCODE -ne 0) { throw '插件构建失败' }
} finally {
    Pop-Location
}
```

按仓库 Node 版本文件和各前端项目锁文件选择工具。所有验证命令逐条检查退出码，失败停止依赖该结果的步骤。宿主 Cake 负责 SDK，插件 Cake 负责插件。CI 显式选择全部项目并校验 ZIP 内容、清单、依赖和首次启动，避免只列文件。更新宿主发布工作流中的 SDK 包清单。见 `build/build.cs:111–173,486–489`、`.github/workflows/release-host.yml:274–285`、插件仓库 `.github/workflows/ci.yml:42–56`。

#### 平台与数据路径

- 保持 win-x64、win-arm64、linux-x64、linux-arm64、osx-x64 与 osx-arm64 发布矩阵。Windows 实测 WebView2，macOS 和 Linux 在对应原生环境验证可用后端及不可用时的提示或既有降级行为，分别记录构建结果和运行结果。
- 桌面与 CLI 都先确定数据路径，再执行迁移和插件发现。验证 `LYBOX_DATA_ROOT` 优先级最高，`LYBOX_PORTABLE=0|1` 可覆盖默认模式。发布布局默认 `{LauncherRoot}/data`，开发输出默认使用平台用户目录。
- 验证 `{DataRoot}/plugins/`、`AVALONIA_EXTRA_PLUGINS_PATH` 及旧 `{AppBaseDir}/plugins/` 的补缺迁移。已有目标不得被覆盖。重复启动不重复迁移，嵌套的自定义数据目录不递归复制。
- 以 [ApplicationPathsTests](../tests/LYBox.Tests/ApplicationPathsTests.cs#L10)、[DataMigrationTests](../tests/LYBox.Tests/DataMigrationTests.cs#L13) 和 [PluginDataDirectoryProvider](../src/Layout/LYBox.Layout.Core/Services/PluginDataDirectoryProvider.cs#L42) 为依据，在隔离数据根目录中验证页面快照、设置和插件发现。

**性能对照**　相同硬件和配置下分别采集无插件、固定插件集合、首次 Web 导航和重复切页。冷启动记录多次独立进程的中位数，RPC 固定请求体与并发度后比较中位数和 P95，内存包含 WebView 子进程。把新增功能与相同负载分开报告。可复现的明显退化须归因和复测，未取得基线的指标标为待测。

**停止发布的条件**　数据丢失、旧插件误加载、清单与模块不一致、会话串页、缺资源、命令不可达或升级后无法恢复时，停止推广并定位问题。重点保留下列回归行为。

| 行为 | 现有测试入口 |
|---|---|
| 数据迁移失败可重试，原始数据不变 | [PluginDataMigrationTests](../tests/LYBox.Tests/PluginDataMigrationTests.cs#L32) |
| 写入运行状态不丢失作者声明 | [PluginManifestPersistenceTests](../tests/LYBox.Tests/PluginManifestPersistenceTests.cs#L54) |
| 会话有效性、来源校验和取消传递 | [WebHostServiceTests](../tests/LYBox.Tests/Rpc/WebHostServiceTests.cs#L14) |
| 页面身份隔离、旧文档禁止回写 | [WebSessionRegistryTests](../tests/LYBox.Tests/Web/WebSessionRegistryTests.cs#L10) 和 [WebViewIpcHostTests](../tests/LYBox.Tests/Rpc/WebViewIpcHostTests.cs#L513) |

## 回退与交付边界

上线前在副本上演练 2.x 升级。保留可匹配的旧宿主、旧插件包及升级前一致的数据备份。遇到问题停止写入，保留升级后的数据副本，在隔离目录验证旧组合可读取旧数据，再协调恢复。不可把已升级的数据直接交给旧宿主，也不可先卸载再重装。

新旧组合按版本成套切换。新宿主对不支持的旧包给出明确升级提示，拒绝前不执行 DLL。沿用启用、禁用、升级和卸载重启生效，DLL 锁定时不覆盖。实际对外发布、标签及推送需另有明确指令。
