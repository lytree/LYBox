# 更新日志

LYBox 宿主与插件 SDK 共用同一版本号（`version.props` 的 `<LyboxVersion>`）。

## [2.4.1] - 2026-12-16

### 新增

- **首页工具发现**：新增产品说明、“全部工具”标题与数量、分组浏览、无工具空状态和无搜索结果空状态，提供“前往插件管理”“清除筛选”操作。
- **统一应用路径**：发布布局默认使用启动器旁 `data/` 便携目录；支持 `LYBOX_DATA_ROOT`（最高优先级）与 `LYBOX_PORTABLE=0|1` 显式控制；便携目录不可写时告警并回退平台用户目录。
- **宿主启动期数据迁移**：在 EF Core 迁移和插件发现前自动补缺迁移旧用户数据与旧程序目录数据。SQLite 先在线备份再合并，设置按 Key 合并（较新来源优先），拒绝高版本数据库降级；文件冲突不覆盖，迁移可重入且保留旧来源。
- **插件数据版本迁移契约**：`LYBox.Plugin.Shared` 新增可选 `IPluginDataMigration` 接口，支持自定义数据目录名、版本化 staging、原子替换、失败恢复与跨进程锁。
- **Web RPC 会话与调用生命周期**：新增会话注册表（过期、撤销、按插件撤销、来源/页面绑定）与文档级调用跟踪（拒绝重复活动 ID、取消/超时、页面导航清理、旧文档响应隔离）；前端 `AbortSignal`/`timeout` 在 WebView 与 HTTP 两种传输中均通知宿主取消。
- **共享 .NET 运行时发布**：自包含发布时 GUI 与控制台启动器共用一份 `shared/` 运行时与 `host/fxr/`，减少发布包体积。
- CI 新增独立的 Windows 测试任务，覆盖数据目录、锁与路径大小写等平台差异行为。

### 改进

- 受管插件目录统一为 `{DataRoot}/plugins/`；旧 `{AppBaseDir}/plugins/` 与 `{LauncherRoot}/plugins/` 在启动时补缺复制，不删除原目录。`AVALONIA_EXTRA_PLUGINS_PATH` 仍作为只读开发目录。
- 桌面宿主与控制台 CLI 共用同一路径解析与数据迁移入口，数据库、日志、插件安装与插件数据目录保持一致。
- 补全导航与主题语义画刷资源，优化导航项高度、选中指示、分隔线及明暗主题适配。
- 构建脚本分别 staging 桌面与控制台发布产物后再合并，避免增量发布时丢失启动器；发布清理保留 `shared/`、`host/`、`data/` 目录。
- 更新 `README.md`、`AGENTS.md`、`docs/USAGE.md`、`docs/Plugin-Upgrade-Evaluation.md` 中关于数据目录与插件发现路径的说明。

### 依赖升级

- Avalonia `12.2.2`、Irihi.Ursa `2.3.2`、ProDataGrid `12.2.0.1`
- EF Core 与 Microsoft.Extensions `10.0.16`；Serilog `4.4.2`、Serilog.Sinks.Console `6.1.2`
- HarfBuzzSharp `14.4.0.202`、System.CommandLine `2.0.16`
- TUnit `1.94.1`、System.Text.Json / SystemEvents `10.0.16`
- PublishWithSatoriGC SDK `10.0.17-satori.48733476727.1`

### 升级提示

- 正式发布包默认启用便携模式，数据保存在 `{LauncherRoot}/data/`。如需沿用平台用户数据目录，请设置 `LYBOX_PORTABLE=0`。
- 首次启动会将旧数据补齐到新数据根，冲突文件不会被覆盖，旧目录会保留用于回滚。

## [2.4.0] - 2026-11-24

- 升级 Avalonia 12.2.0 / EF Core 10.0.15。
