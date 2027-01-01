# 玻璃拟态主题设计与配色对照（Glass Theme）

> 分支：`feature/glass-theme`（基于 `main` @ `e332452` / tag `V2.4.0-beta.4`）
> 提交：`7ffb928` 主题：参考 MiHomeHub 玻璃拟态重制深浅双主题样式
> 状态：**已实施，编译通过**（`LYBox.Launcher.Desktop` 全量构建 0 错误）

---

## 1. 背景与参考

参考 [lytree/MiHomeHub](https://github.com/lytree/MiHomeHub)（Avalonia 11 + .NET 10 的米家控制中心）的视觉体系，对 LYBox 宿主的深浅双主题做玻璃拟态（Glassmorphism）重制：

- 半透明卡片 + 分层圆角 + 克制的光影，两套配色各自成体系
- 深色底是「中性偏冷的深灰蓝」而非近黑；浅色底是「冷灰纸面」
- 描边与投影统一用墨蓝 `#0F172A` 低透明度，不再混用中性灰黑
- 品牌色从 DevToys 天蓝 / 蓝换为 MiHomeHub 品牌紫

参考仓库本地副本：`G:/Workbuddy/reference/MiHomeHub`，设计 token 全集见其 `Themes/Brushes.axaml`。

## 2. 改动范围

| 文件 | 改动 |
|---|---|
| `src/Layout/LYBox.Layout.Ursa/Theme/FluentDesign/Dark.axaml` | 深色主题 token 整体重制（键名不变，只换值） |
| `src/Layout/LYBox.Layout.Ursa/Theme/FluentDesign/Light.axaml` | 浅色主题 token 整体重制（键名不变，只换值） |
| `src/Layout/LYBox.Layout.Ursa/Theme/FluentDesign/FluentDesignStyles.axaml` | 卡片圆角 / 投影换新台阶；内容区改为浮起玻璃面板 |
| `src/Layout/LYBox.Layout.Ursa/Views/MainView.axaml` | 搜索建议弹层、加载提示卡两处圆角 8 → 12 |

**兼容性**：所有资源键（`Fluent*` / WinUI 3 token）保持原名，`FluentDesignStyles.axaml` 之外的全部样式与插件页面零改动自动继承新皮肤。

## 3. 深色主题配色对照

### 3.1 品牌色 / 强调色

| Token | 旧值（DevToys） | 新值（MiHomeHub） | 说明 |
|---|---|---|---|
| `FluentColorPrimary` / `FluentAccentBrush` | `#62CDFE` | `#8B7CFF` | 品牌紫（MiHomeHub AccentBrush） |
| `FluentColorPrimaryPointerover` | `#E662CDFE` | `#9B8CFF` | 悬停提亮一档 |
| `FluentColorPrimaryActive` / Pressed | `#CC62CDFE` | `#7C5CFC` | 按下压深 |
| `FluentColorPrimaryLight*` | `#26/33/4062CDFE` | `#24/33/40 8B7CFF` | 紫色软底（选中态用） |
| `FluentColorLink` | `#9AECFE` | `#B3A8FF` | 链接用更亮的紫 |
| `FluentAccentForegroundBrush` | `#000000` | `#FFFFFF` | 紫底白字（MiHomeHub AccentInkBrush） |
| `TextOnAccentFillColor*` | `#000000` 系 | `#FFFFFF` 系 | 同步换白 |

### 3.2 文本层级

| Token | 旧值 | 新值 | 说明 |
|---|---|---|---|
| `FluentColorText0` | `#FFFFFF` | `#E9ECF3` | 主文（MiHomeHub 文本主色，略柔） |
| `FluentColorText1` | `#C4FFFFFF` | `#99A1B3` | 次文（MiHomeHub TrayItemInk） |
| `FluentColorText2` | `#87FFFFFF` | `#646C7E` | 弱文（MiHomeHub TrayHint） |
| `FluentColorText3` / Disabled | `#5CFFFFFF` | `#45506A` | 禁用/占位 |

### 3.3 背景 / 表面（三层台阶）

| Token | 旧值 | 新值 | 说明 |
|---|---|---|---|
| `FluentShellBackgroundBrush` | `#202020` | `#0B0C11` | 外壳（MiHomeHub BgBrush） |
| `FluentPageBackgroundBrush` | `#282828` | `#131519` | 页面/面板（MiHomeHub PanelBrush） |
| `FluentNavPaneBackgroundBrush` / `FluentTitleBarBackgroundBrush` / `FluentSubtleBrush` | `#202020` | `#131519` | 侧栏/标题栏与面板同层 |
| `FluentColorBackground3` | `#2C2C2C` | `#1A1D26` | 抬升层 |
| `FluentShellMicaBrush` | `#D9202020` | `#D90B0C11` | Mica 半透明外壳 |
| `FluentCardBackgroundBrush` | `#0DFFFFFF`（9% 白） | `#D121232C` | 卡片 82% 半透明（MiHomeHub CardBrush） |
| `FluentCardSecondaryBackgroundBrush` | `#08FFFFFF` | `#D12C2E38` | 次级卡片（MiHomeHub Card2Brush） |
| `FluentCardBackgroundPointeroverBrush` | `#3F3F3F` | `#E6292B35` | 悬停提亮一档 |
| `FluentFlyoutBackgroundBrush` | `#2C2C2C` | `#20222A` | 浮层不透明合成色（CardSolidBrush） |

### 3.4 描边 / 选中态 / 搜索框

| Token | 旧值 | 新值 |
|---|---|---|
| `FluentCardStrokeBrush` | `#1A000000`（黑 10%，深色下不可见） | `#1AFFFFFF`（白 10% 细线） |
| `FluentCardStrokePointeroverBrush` | `#1A000000` | `#24FFFFFF` |
| `FluentShellContentBorderBrush` | `#1A000000` | `#14FFFFFF` |
| `FluentDividerBrush` | `#0FFFFFFF` | 不变 |
| `FluentSearchBoxBackgroundBrush` | `#0FFFFFFF` | `#8021232C`（卡色 50% 透，MiHomeHub SearchBgBrush） |
| `FluentNavItemSelectedBackgroundBrush` | `#10FFFFFF` | `#248B7CFF`（品牌紫软底） |
| `FluentNavItemSelectedHoverBrush` | `#10FFFFFF` | `#338B7CFF` |
| `FluentColorBorder` | `#1A000000` | `#14FFFFFF` |

### 3.5 投影（墨蓝 #0F172A）

| Token | 旧值 | 新值 |
|---|---|---|
| `FluentCardBoxShadow` | 无影 | `0 1 2 0 #050F172A, 0 5 16 0 #080F172A` |
| `FluentCardPointeroverBoxShadow` | 无影 | `0 3 8 0 #0D0F172A, 0 10 24 0 #140F172A` |
| `FluentPaneBoxShadow`（浮层侧栏/弹层） | 无影 | `0 2 5 0 #2E000000, 0 4 11 0 #3A000000` |
| `FluentShellContentBoxShadow` | 无影 | `0 2 8 0 #0D0F172A` |
| `FluentColorShadow` | 无影 | 同 CardBoxShadow |

### 3.6 首页 Hero（渐变玻璃横幅）

| Token | 旧值（DevToys 紫） | 新值 |
|---|---|---|
| `FluentHeroBackgroundBrush` | `#805B2A86` 纯色 | **对角渐变**：`#8F8B7CFF`（紫）→ `#557C5CFC`（深紫）→ `#2E7AD4FF`（淡青） |
| `FluentHeroDecorationBrush` | `#1A9AECFE` | `#26FFFFFF`（白色玻璃系装饰，兜底保留） |
| `FluentHeroGlowBrush` | — | 径向渐隐辉光：`#598B7CFF` → 透明 |
| `FluentHeroGlassRingBrush` | — | **渐变描边**：`#709B8CFF`（亮紫）→ `#4D7AD4FF`（青） |
| `FluentHeroGlassDotBrush` | — | **径向玻璃珠**：`#66FFFFFF`（高光）→ `#4D9B8CFF` → `#2E7C5CFC` |
| `FluentHeroGlowAltBrush` | — | 径向青色副辉光：`#4D7AD4FF` → 透明 |

装饰层（IntroductionDemo，全部渐变玻璃）：紫色辉光球（340px）+ 青色副辉光（右下 260px）+ 渐变描边大圆环（右上）+ 径向玻璃圆珠（右中）+ 渐变描边小圆环（左下）。

## 4. 浅色主题配色对照

### 4.1 品牌色

| Token | 旧值（WinUI 蓝） | 新值 | 说明 |
|---|---|---|---|
| `FluentColorPrimary` / `FluentAccentBrush` | `#0067C0` | `#7C5CFC` | 浅色下压深一档保证白字对比度（MiHomeHub FieldLineFocusBrush） |
| Pointerover / Active | `#E6/CC0067C0` | `#6B4DF0` / `#5C40E0` | 浅色下悬停反而压深 |
| `FluentColorFocusBorder` | `#0067C0` | `#7C5CFC` | |
| `FluentColorLink` | `#003E92` | `#5C40E0` | |

### 4.2 文本层级（中性黑 → 墨蓝）

| Token | 旧值 | 新值 |
|---|---|---|
| `FluentColorText0` | `#E4000000` | `#1A2233` |
| `FluentColorText1` | `#9E000000` | `#525D73` |
| `FluentColorText2` | `#72000000` | `#78829A` |
| `FluentColorText3` / Disabled | `#5C000000` | `#99A1B3` |

### 4.3 背景 / 表面（冷灰纸面三层）

| Token | 旧值 | 新值 | 说明 |
|---|---|---|---|
| `FluentShellBackgroundBrush` | `#F3F3F3` | `#E6EAF1` | 外壳（MiHomeHub BgBrush 浅色） |
| `FluentPageBackgroundBrush` | `#F9F9F9` | `#F7F9FC` | 面板（MiHomeHub PanelBrush 浅色） |
| `FluentNavPaneBackgroundBrush` / `FluentTitleBarBackgroundBrush` / `FluentSubtleBrush` | `#F3F3F3` | `#F7F9FC` | |
| `FluentShellMicaBrush` | `#B3F3F3F3` | `#B3E6EAF1` | |
| `FluentCardBackgroundBrush` | `#B3FFFFFF` | `#FFFFFF` | 纯白实卡，层次交给投影（MiHomeHub CardBrush 浅色） |
| `FluentCardSecondaryBackgroundBrush` | `#80F6F6F6` | `#F0F3F8` | 次级卡（Card2Brush 浅色） |
| `FluentCardBackgroundPointeroverBrush` | `#EEEEEE` | `#F3F6FD` | 冷灰悬停（GhostBtnHoverBrush 浅色） |
| `FluentFlyoutBackgroundBrush` | `#FFFFFF` | 不变 | |

### 4.4 描边 / 选中态 / 搜索框（墨色低透）

| Token | 旧值 | 新值 |
|---|---|---|
| `FluentCardStrokeBrush` | `#0F000000` | `#140F172A`（MiHomeHub LineBrush 浅色） |
| `FluentShellContentBorderBrush` | `#0F000000` | `#140F172A` |
| `FluentDividerBrush` | `#0F000000` | `#0A0F172A` |
| `FluentSearchBoxBackgroundBrush` | `#B3FFFFFF` | `#80F0F3F8`（SearchBgBrush 浅色） |
| `FluentNavItemSelectedBackgroundBrush` | `#09000000` | `#247C5CFC`（品牌紫软底） |
| `FluentSubtleHoverBrush` | `#09000000` | `#120F172A` |
| `ControlElevationBorderBrush` 渐变 | `#5C/0F 000000` | `#330F172A → #0A0F172A` |

### 4.5 投影（墨蓝 #0F172A，深色同公式）

| Token | 旧值 | 新值 |
|---|---|---|
| `FluentCardBoxShadow` | 无影 | `0 1 2 0 #0A0F172A, 0 5 16 0 #0D0F172A` |
| `FluentCardPointeroverBoxShadow` | 无影 | `0 3 8 0 #140F172A, 0 10 24 0 #1A0F172A` |
| `FluentPaneBoxShadow` | 无影 | `0 2 4 0 #140F172A, 0 4 10 0 #1C0F172A` |
| `FluentShellContentBoxShadow` | 无影 | `0 2 8 0 #0A0F172A` |

### 4.6 首页 Hero（渐变玻璃横幅）

| Token | 旧值（DevToys 绿紫） | 新值 |
|---|---|---|
| `FluentHeroBackgroundBrush` | `#598300FF` 纯色 | **对角渐变**：`#597C5CFC`（紫）→ `#336B4DF0`（深紫）→ `#267AD4FF`（淡青），低透明度保证墨蓝文字可读 |
| `FluentHeroDecorationBrush` | `#0F8300FF` | `#3DFFFFFF`（白色玻璃系装饰，兜底保留） |
| `FluentHeroGlowBrush` | — | 径向渐隐辉光：`#4D7C5CFC` → 透明 |
| `FluentHeroGlassRingBrush` | — | **渐变描边**：`#5E7C5CFC`（紫）→ `#407AD4FF`（青） |
| `FluentHeroGlassDotBrush` | — | **径向玻璃珠**：`#8CFFFFFF`（高光）→ `#5E9B8CFF` → `#337C5CFC` |
| `FluentHeroGlowAltBrush` | — | 径向青色副辉光：`#337AD4FF` → 透明 |

Hero 文字维持墨蓝 `#1A2233` 系。
| Hero 文字 | 黑色系 | 墨蓝 `#1A2233` 系 |

> 语义色（Success / Warning / Danger）：深色换为 MiHomeHub 语义色（绿 `#5EC98A` / 橙 `#FFC46B` / 红 `#FF8A99`），浅色保留 WinUI 语义色但软底改冷纸色调。

## 5. 圆角台阶（对齐 MiHomeHub RLg/R/RSm/RCtl）

| Token / 样式 | 旧值 | 新值 | MiHomeHub 对应 |
|---|---|---|---|
| `ControlCornerRadius` | 4 | **10** | RCtl 10 |
| 小卡 / 弹层（ToolCard、SettingsCard、PluginDataCard、DataCard、ComboBox PopupBorder、ContextMenu、搜索建议弹层、加载卡） | 8 | **12** | RSm 12 |
| 大卡 / 对话框（`FluentCard`、`Button.FluentCard`、`FluentContentDialogSurface`、`FluentHeroBanner`） | 8 | **16** | R 16 |
| `CardCornerRadius` / `OverlayCornerRadius` | 8 | **16** | R 16 |

## 6. 样式与布局变化

### 6.1 卡片投影（FluentDesignStyles.axaml）

- `FluentCard` / `FluentElevatedCard` / `FluentPluginCommandCard` / `FluentPluginDataCard` / `FluentDataCard` / `FluentContentDialogSurface` / ComboBox 弹层：硬编码黑色投影（`#000000` 系）→ 墨蓝 `#0F172A` 系双层软影
- `Border.FluentCard` 悬停：描边变紫不变，投影加深表现浮起

### 6.2 主内容区改为浮起玻璃面板（`FluentMainContentSurface`）

| 属性 | 旧（DevToys 接缝式） | 新（MiHomeHub 分层式） |
|---|---|---|
| `CornerRadius` | `8,0,0,0`（仅左上角） | `16`（四角） |
| `BorderThickness` | `1,1,0,0` | `1` |
| `Margin` | `0`（贴边） | `8,4,8,8`（四周留缝露出外壳底色） |
| `BoxShadow` | `FluentPaneBoxShadow` | `FluentShellContentBoxShadow`（贴地软影） |

内容区以「浮起圆角卡」悬浮在外壳之上，与侧栏、外壳拉开层次；页面自身内边距不受影响。

### 6.3 其他页面玻璃装饰补齐（全面排查后）

排查范围：`Pages/`（首页 / 导航演示 / 插件管理 / 设置）、`Dialogs/`、`Views/`（启动屏 / 标题栏）、`Controls/`（顶导 / 命令条）。页面与对话框无硬编码颜色，卡片均走 `FluentCard` / `FluentSettingsCard` 已自动继承玻璃 token；补齐以下漏项：

| 位置 | 旧 | 新 |
|---|---|---|
| 工具卡图标瓦片 `FluentToolIconTile`（首页） | 平涂瓦片（深 `#14FFFFFF` / 浅 `#FFFFFFFF` 纯白贴白卡，隐形） | 新 token `FluentToolTileBrush` 紫→青低透渐变底 + `FluentHeroGlassRingBrush` 1px 渐变描边，圆角 12→16 |
| 退出确认对话框 `ExitConfirmDialog` | 裸警告图标 | 56px 玻璃圆盘：`FluentColorWarningLight` 软底 + 语义色描边，圆角 16 |
| 启动屏 `MainSplashWindow` / `MvvmSplashWindow` | 圆角 8 + 黑投影 `#22000000` | 圆角 12 + 墨蓝投影 `#220F172A`（照片上的黑色渐隐遮罩为功能性设计，保留） |

`FluentIconSurfaceBrush` token 保留但不再被引用（可后续清理）。

### 6.4 第二轮全量排查补齐（含 Setter 写法与插件视图）

首轮排查只匹配了内联 `CornerRadius="8"` 写法，第二轮补扫 Setter 写法（`Property="CornerRadius"`）与 `Layout.Ursa` 之外的插件视图（`src/Plugin/`），补齐：

| 位置 | 旧 | 新 |
|---|---|---|
| Web 插件根 Border `WebPluginView`（`src/Plugin/.../Web/`） | 方角 + 1px 描边，贴满 16px 圆角内容面板时四角戳出 | 圆角 15（内容面板 16 − 1px 描边的内缘）+ `ClipToBounds` |
| 顶部导航 `FluentTopNavigation` | hover 项 / 「更多」/ 溢出菜单项圆角 4；溢出浮层圆角 8 + 硬编码黑投影 `#29000000` | hover 项等 8；浮层 12 + `FluentPaneBoxShadow` token |
| 命令条 `FluentCommandBar` | 同上（4 / 8 + 硬编码投影） | 同上（8 / 12 + token） |
| 导航演示 `DemoCard`（FluentNavigationDemo 页内样式） | 圆角 8 | 12 |
| 工具状态徽章 `Badge.ToolStatus`（首页） | 圆角 4 | 6 |
| Web 插件开发工具栏模式徽章 | 圆角 4 | 6 |

排查确认无遗漏的文件：`UILoggerPanel`（走 `CardBorder` 主题自动继承）、`SingleView`、`TitleBarRightContent`、`SettingsPage`（透明投影为占位设计）。启动屏墨蓝投影 `#220F172A` 为上一轮新值，保留。

## 7. 验证与预览

```powershell
# 构建（已验证 0 错误；12 个警告均为项目原有空引用/平台兼容警告）
dotnet build src/App/LYBox.Launcher.Desktop/LYBox.Launcher.Desktop.csproj -c Debug

# 运行预览深浅双主题（标题栏右侧 ThemeToggleButton 切换）
dotnet run --project src/App/LYBox.Launcher.Desktop
```

## 8. 后续可选项

- ~~首页 Hero 头图对齐 MiHomeHub 渐变玻璃横幅~~ **已实施**：对角紫青渐变底 + 渐变玻璃装饰层（渐变描边圆环 / 径向玻璃圆珠 / 紫青双辉光，token：`FluentHeroGlassRingBrush` / `FluentHeroGlassDotBrush` / `FluentHeroGlowBrush` / `FluentHeroGlowAltBrush`）
- 场景卡悬停浮起（translate + shadow transition）、抽屉右侧滑入等交互可后续补充
- MiHomeHub 的「卡片阴影强度可调」设置项可考虑移植（CardBrush/投影 token 已集中在两个主题文件，易于做运行时替换）
