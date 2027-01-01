# LYBox SDK 3.0 公共 API 与插件开发示例

[架构设计](Plugin-SDK-3.0-Design.md) · [迁移与验收计划](Plugin-SDK-3.0-Migration.md)

> **SDK 3.0 设计基线已定稿，暂不实施。** 示例用于说明接口设计，省略命名空间、已有业务类型和无关项目属性，尚未编译。

## 插件作者需要写什么

以下载器为例，保留已有下载任务的导航键，假设增加一个独立的 Web 统计页。两页在同一桌面进程中使用相同的下载服务。命令行是独立进程，只复用业务代码和允许共享的数据。

```csharp
[GenerateMetadata]
[WebPage("Downloader_Stats", "stats/index.html",
    Header = "NAV_Downloader_Stats", ParentKey = "NAV_Downloader")]
public partial class DownloaderPlugin
{
    public Task InitializeAsync(IServiceCollection services)
    {
        RegisterDownloadServices(services);
        return Task.CompletedTask;
    }
}
```

示例中的 `RegisterDownloadServices` 代表现有业务注册，包括创建 `DownloadTaskCenter` 所需的路径工厂。项目仍在 csproj 声明 PluginId、PluginName、PluginAuthor、PluginDescription、PluginVersion 和 MinPluginSdkVersion。迁移时沿用现有 ID。声明和包引用决定能力，去掉单选的 PluginKind。一个插件一个生成入口、一个清单、一个 ZIP。

### 依赖选择

- 所有插件使用 `LYBox.Plugin.Core` 与仅用于编译的 `LYBox.Plugin.Generators`。生成器按 analyzer 引用，不进入插件运行目录。模板统一管理 SDK 版本和公共引用。
- 原生页增加 `LYBox.Plugin.Avalonia`，Web 页增加 `LYBox.Plugin.Web`，CLI 增加 `LYBox.Plugin.CommandLine`。按需组合。Web SDK 不传递引用 Avalonia、Ursa、WebView、ASP.NET Core 或 EF Core。插件主动需要的业务库另行引用。
- Core 只向 Web 和原生端提供与 UI 无关的元数据、生命周期、菜单数据和宿主服务接口。原生控件、图标资源字典、视图工厂放入 Avalonia 包。Web 页面引用宿主 Fluent 图标键或声明插件专属图标资源，由宿主解析。

### 入口与依赖注入

保留 `[GenerateMetadata]` 与 `partial`，入口继续通过生成器获得 `IPlugin` 和元数据。保留现有三个可选钩子，避免每个插件都要写空方法。各钩子保留默认实现，接口签名如下。

```csharp
Task InitializeAsync(IServiceCollection services);
Task RegisterAsync(IServiceProvider services);
Task ShutdownAsync();
```

加载阶段只创建入口。InitializeAsync 收集服务，容器建立后再运行 RegisterAsync。设置、资源和数据迁移沿用原顺序。退出时先停止任务和页面会话，再调用 ShutdownAsync，最后释放容器。入口构造时不解析尚未建立的服务。

插件级后台服务由容器管理。原生页面拥有与缓存项对应的作用域，Web 文档拥有会话作用域，CLI 每次执行拥有独立作用域。框架负责一次性释放自己创建的作用域，插件不得释放从容器借用的单例。CLI 避免调用依赖桌面窗口的注册逻辑。

## 原生页面

```csharp
[NavigationItem("Downloader_Console")]
[Menu("NAV_Downloader_Console", ParentKey = "NAV_Downloader")]
[ViewMap(typeof(Pages.DownloadConsolePage))]
public partial class DownloadConsoleViewModel(DownloadTaskCenter jobs)
    : ObservableObject
{
    public DownloadTaskCenter Jobs { get; } = jobs;
}
```

建议让 `Menu` 在同一类型上默认复用 `NavigationItem` 的键，并保留显式键和纯父菜单。沿用 ViewLocator、导航键、ParentKey、编译绑定与 Fluent 资源。无菜单的可导航页面和仅用于模板的 ViewMap 仍然有效。

视图和 VM 优先解析显式 DI 注册，否则由生成工厂按构造参数解析依赖。避免生成 `GetService(...) ?? new T()` 迫使插件补无参构造。多个可用构造函数无法判定时给出源码诊断。运行期缺少依赖时报告插件、页面及缺失服务。

原生插件省去 WebPage 和 Web 包即可。验证样例包括 Downloader 的带参 VM 与 DateTime 的计时器释放。现状见 `DouyinHomeViewModel.cs:15–17,62–64`、`ClockDemoViewModel.cs:9–25`。

## Web 页面与 RPC

字帖插件只需 C# 入口、命令、前端和资源。宿主为每个导航键创建独立页面上下文。入口路径相对插件声明的资源根目录，默认 `wwwroot`。声明多页时允许共用该目录。示例中的持久化为可选配置。

```csharp
[GenerateMetadata]
[WebPage("Zitie", "index.html", Header = "字帖生成器",
    State = PageStateMode.Persistent, StateVersion = 1)]
public partial class ZitiePlugin { }

public sealed class ZitieCommands(IPageFileDialogs dialogs)
{
    [RpcCommand("pickExport", PageId = "Zitie")]
    public Task<string?> PickExportAsync(
        ExportRequest request, CancellationToken ct)
        => dialogs.PickSavePathAsync(request.FileName, ct);
}

public sealed record ExportRequest(string FileName);
```

示例仅说明文件对话框的归属。实际迁移保留现有完整导出命令，用户取消时返回空结果且不写文件。宿主通过当前有效会话提供窗口，业务代码继续处理导出、文本编码和打印。对话框接口不公开 TopLevel 或 StorageProvider。

### 前端调用

```typescript
const page = await lybox.ready();
const draft = await page.state.load<EditorState>();
if (draft !== null) restoreEditor(draft);

const api = createZitieCommandsClient(page);
const path = await api.pickExport({ fileName: "字帖.pdf" });
```

运行时由宿主提供，普通 HTML 可直接使用注入的桥接对象。Vite 在构建前获取生成的 JS 和类型声明。前端等待 ready 完成，表示会话、命令和状态接口均可用。生产 WebView 和开发代理使用相同的命令名、序列化规则及错误结构。

- RPC 接受零个或一个 JSON 请求对象，可追加 CancellationToken。支持异步结果和空结果。命令名显式指定时原样使用，省略时由同一生成模型确定，客户端和后端共用结果。禁止手工拼接不同名称。对现有签名逐项迁移。
- 指定 PageId 的命令仅供该页面使用。未限定页面的插件命令可在本插件各 Web 页调用，窗口服务仍从本次会话取得。同一页面可见范围内的重名命令在构建期报错。参数无效、取消、会话过期及处理失败分别返回稳定错误码。
- 原生桥和 HTTP 都从宿主已验证的会话得出插件和页面身份。RPC 回包、定向事件及 Channel 仅送达原会话。共享通知使用显式插件广播。刷新、断连或关闭时取消当前请求和订阅，插件后台下载继续运行。

### 页面服务接口

C# 命令从 DI 获取当前页面服务。由宿主提供页面身份、窗口和会话取消令牌，调用方无需传入插件 ID。命令通过 CancellationToken 感知本次调用被取消。

```csharp
public interface IPageFileDialogs
{
    Task<string?> PickSavePathAsync(string fileName, CancellationToken ct);
    Task<string?> PickOpenPathAsync(string title, CancellationToken ct);
}

public interface IPageEvents
{
    Task EmitAsync<T>(string name, T data, CancellationToken ct);
    Task BroadcastAsync<T>(string name, T data, CancellationToken ct);
}
```

以上为最小签名示例。完整文件选择器保留过滤器与扩展名，取消时返回 null。`EmitAsync` 仅发给当前会话，`BroadcastAsync` 显式发给本插件的活动会话。后台服务需要广播时用独立的插件级事件服务，不长期持有页面对象。

### 页面状态

默认使用 `PageStateMode.Memory`。上面的字帖示例显式开启 `PageStateMode.Persistent`，用于说明跨重启恢复。插件可以按页面分别选择模式。

```typescript
// 编辑时保存
await page.state.save({ text, paper, cellSize });
```

用户主动清除时单独调用 `await page.state.clear()`。

`load<T>()` 在无记录时返回 null，`save()` 在宿主确认后完成，`clear()` 清除当前页已保存状态。Memory 为默认值，Persistent 按页声明。快照只含插件主动提交的 JSON，宿主按 PluginId 和稳定 PageId 分区，写入时核对会话代次和更新顺序。

编辑中合并频繁更新，正常导航前提交未确认改动。恢复成功后才开启自动保存。写入失败保留上一份快照并提示，突发退出只承诺恢复最近已确认的持久快照。退出时内存状态清空。会话令牌、DOM、窗口对象与正在执行的请求均不作为状态保存。

持久状态复用 `IPluginDataDirectoryProvider.GetSubDirectory` 下的专用目录。临时写入成功后原子替换。版本不兼容或损坏时仅跳过该页，给出清除或迁移入口。持久模式改回内存后不再读取旧快照，清除操作同时覆盖旧副本。停用保留，卸载按宿主数据清理规则处理。

## CLI 与组合能力

```csharp
[PluginCommand("hikcam", Description = "搜索摄像头")]
public sealed class CameraCommands : IPluginCommandRegistrar
{
    public void RegisterCommands(PluginCommandRegistrationContext context)
        => context.Command.Subcommands.Add(CreateScanCommand());
}
```

上例假设已有 CreateScanCommand。建议保留 System.CommandLine 命令树，将 ID 取自项目，别名和帮助来自命令声明，删去注册器上重复的身份属性。每个插件一个 CLI 根命令，允许多个子命令。保留现有别名、按 ID 调用、运行配置和输出模式。无 CLI 能力时在业务初始化前给出明确提示。

## 生成物与边界

建议采用单一声明路径。显式调用注册 API 便于动态组合，但会让构建前枚举页面、生成客户端和检查冲突变得困难。固定页面和命令用特性，运行期仅通过 DI 注入服务和业务行为。

插件作者只填写业务声明。生成器产生一个模块入口和按需描述符。保留 `IGeneratedPluginModule.Ui` 作为唯一 UI 注册入口，公共描述符仅含导航与菜单数据。原生工厂留在 Avalonia 扩展，Web 扩展提供页面和 RPC 绑定。CLI 扩展独立创建命令树。宿主统一消费，避免加载时重复扫描同一页面。

构建目标读取生成的只读元数据，生成完整 `plugin.json` 和前端客户端。可采用程序集级元数据配合构建任务只读提取，禁止在构建时执行插件入口。清单声明与运行时描述符来自同一模型。项目内重复键、命令冲突、入口缺失、越界路径、错误包引用均应在编译或打包时定位。

#### 对照现有实现

- [插件入口和图标资源](../src/Plugin/LYBox.Plugin.Shared/IPlugin.cs#L9) 与[生成模块的视图工厂](../src/Plugin/LYBox.Plugin.Shared/Generated/GeneratedPluginModule.cs#L18)
- [模块生成](../src/Plugin/LYBox.Plugin.Generators/MetadataGenerator.cs#L199)、[RPC 客户端生成](../src/Plugin/LYBox.Plugin.Generators/RpcCommandGenerator.cs#L165)与[命令路由](../src/Plugin/LYBox.Plugin.Shared.Web/Rpc/PluginRpcDispatcher.cs#L12)
- [CLI 注册器](../src/Plugin/LYBox.Plugin.CommandLine/IPluginCommandRegistrar.cs#L11)与[宿主服务装配](../src/App/LYBox.Launcher.Console/PluginCliHost.cs#L117)
