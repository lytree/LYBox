using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net;
using LYBox.Layout.Core.Services;
using LYBox.Plugin.Shared;
using LYBox.Plugin.Shared.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;

namespace LYBox.Layout.Core.ViewModels;

public partial class IntroductionDemoViewModel : ObservableObject, IDisposable
{
    [ObservableProperty] private double _ratingValue = 3.5;
    [ObservableProperty] private int _sliderValue = 50;
    [ObservableProperty] private IPAddress? _ipAddress = new IPAddress(new byte[] { 192, 168, 1, 1 });
    [ObservableProperty] private double _lowerValue = 20;
    [ObservableProperty] private double _upperValue = 80;
    [ObservableProperty] private DateTime _startDate = DateTime.Today;
    [ObservableProperty] private DateTime _endDate = DateTime.Today.AddDays(7);
    [ObservableProperty] private DateTime _dateTime = DateTime.Now;
    [ObservableProperty] private TimeSpan _startTime = new TimeSpan(9, 0, 0);
    [ObservableProperty] private TimeSpan _endTime = new TimeSpan(17, 0, 0);

    private readonly ILocalizationService? _localizationService;
    private readonly INavigationService? _navigationService;
    private readonly string? _groupKey;
    private List<ToolItem> _allItems = [];
    private bool _updatingCategories;
    private bool _disposed;

    /// <summary>
    /// 分类目录页的父级菜单 Key；为 null 时表示首页（全部工具）。
    /// </summary>
    public string? GroupKey => _groupKey;

    /// <summary>首页显示欢迎横幅；分类目录页只显示分类标题。</summary>
    public bool ShowWelcome => _groupKey is null;

    /// <summary>分类筛选标签（首项为「全部」，数量不足时不展示）。</summary>
    public ObservableCollection<ToolCategoryItem> Categories { get; } = [];

    /// <summary>当前选中的分类；GroupKey 为 null 表示「全部」。</summary>
    [ObservableProperty] private ToolCategoryItem? _selectedCategory;

    /// <summary>分类标签是否展示（首页且分类数足够多时）。</summary>
    [ObservableProperty] private bool _showCategories;

    /// <summary>「最近使用」工具卡片（仅首页、未筛选时展示）。</summary>
    [ObservableProperty] private IReadOnlyList<ToolItem> _recentItems = [];

    /// <summary>是否存在最近使用记录。</summary>
    [ObservableProperty] private bool _hasRecentTools;

    /// <summary>工具计数文案，形如「3 / 12 个工具」。</summary>
    [ObservableProperty] private string _toolCountText = string.Empty;

    /// <summary>当前筛选结果；分组视图下它是各组工具的扁平合集。</summary>
    [ObservableProperty] private IReadOnlyList<ToolItem> _filteredItems = [];

    /// <summary>未搜索且未选择具体分类时的父级分组；筛选时为空并使用扁平列表。</summary>
    public ObservableCollection<ToolCatalogGroup> ToolGroups { get; } = [];

    [ObservableProperty] private bool _showGroups;
    [ObservableProperty] private bool _showFlatTools;
    [ObservableProperty] private bool _showAllToolsHeader;
    [ObservableProperty] private bool _hasTools;
    [ObservableProperty] private bool _hasVisibleTools;

    /// <summary>是否存在搜索关键字或分类筛选。</summary>
    public bool HasActiveFilters => !string.IsNullOrWhiteSpace(SearchText)
                                    || SelectedCategory?.GroupKey is not null;

    /// <summary>头图主标题（欢迎语或分类名）。</summary>
    [ObservableProperty] private string? _welcomeTitle;

    /// <summary>头图产品说明。</summary>
    [ObservableProperty] private string? _welcomeDescription;

    /// <summary>头图版本后缀，形如 v2.3.0-preview.11。</summary>
    [ObservableProperty] private string? _versionText;

    /// <summary>「全部工具」区块标题；分类目录页显示当前分类名。</summary>
    [ObservableProperty] private string _toolsSectionTitle = string.Empty;

    [ObservableProperty] private string _allToolsTitle = string.Empty;
    [ObservableProperty] private string _discoverMoreText = string.Empty;
    [ObservableProperty] private string _openPluginsText = string.Empty;

    [ObservableProperty] private string? _searchText;

    [ObservableProperty] private bool _hasNoResults;
    [ObservableProperty] private bool _hasNoTools;
    [ObservableProperty] private bool _hasSearchNoResults;
    [ObservableProperty] private bool _hasFilterNoResults;
    [ObservableProperty] private string _emptyTitle = string.Empty;
    [ObservableProperty] private string _emptyDescription = string.Empty;
    [ObservableProperty] private string _emptyActionText = string.Empty;
    [ObservableProperty] private bool _showEmptyState;
    [ObservableProperty] private bool _showEmptyClearFiltersAction;
    [ObservableProperty] private bool _showEmptyPluginAction;

    /// <summary>已有工具时只在区块标题旁提供紧凑入口，不重复大卡片。</summary>
    [ObservableProperty] private bool _showDiscoverMore;

    public IntroductionDemoViewModel()
        : this(null)
    {
    }

    public IntroductionDemoViewModel(string? groupKey)
    {
        _groupKey = groupKey;
        _localizationService = ServiceLocator.TryGetService<ILocalizationService>(out var loc) ? loc : null;
        _navigationService = ServiceLocator.TryGetService<INavigationService>(out var nav) ? nav : null;
        if (_navigationService is not null)
            _navigationService.RecentNavigationsChanged += OnRecentNavigationsChanged;
        if (_localizationService is not null)
            _localizationService.CultureChanged += OnCultureChanged;

        VersionText = HostVersion.DisplayText ?? string.Empty;
        RefreshLocalizedText();
        LoadTools();
        WeakReferenceMessenger.Default.Register<IntroductionDemoViewModel, string, string>(this, "SearchChanged", OnSearchChanged);
        WeakReferenceMessenger.Default.Register<IntroductionDemoViewModel, string, string>(this, "MenuChanged", OnMenuChanged);
    }

    private void OnMenuChanged(IntroductionDemoViewModel recipient, string message)
    {
        // 菜单结构/文案发生变化：重载工具并保留可用的筛选状态。
        LoadTools();
        RefreshLocalizedText();
    }

    private void OnCultureChanged(object? sender, CultureInfo culture)
    {
        if (!_disposed)
            RefreshLocalizedText();
    }

    private void OnRecentNavigationsChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
            RefreshRecentItems();
    }

    public void Dispose()
    {
        _disposed = true;
        if (_navigationService is not null)
            _navigationService.RecentNavigationsChanged -= OnRecentNavigationsChanged;
        if (_localizationService is not null)
            _localizationService.CultureChanged -= OnCultureChanged;
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }

    /// <summary>分类菜单的本地化标题（找不到时回退 Key）。</summary>
    private string ResolveGroupTitle(string key)
    {
        if (ServiceLocator.TryGetService<IMenuConfigurationService>(out var menuConfig) && menuConfig is not null)
        {
            var item = menuConfig.GetMenuItemByKey(key);
            if (item is not null)
                return ResolveHeader(item.MenuHeader) ?? item.Key ?? key;
        }
        return key;
    }

    private void OnSearchChanged(IntroductionDemoViewModel recipient, string message)
    {
        SearchText = message;
    }

    partial void OnSearchTextChanged(string? value)
    {
        ApplyFilter();
        OnPropertyChanged(nameof(HasActiveFilters));
    }

    partial void OnSelectedCategoryChanged(ToolCategoryItem? value)
    {
        if (_updatingCategories)
            return;

        OnPropertyChanged(nameof(HasActiveFilters));
        ApplyFilter();
    }

    /// <summary>
    /// 从菜单配置服务加载所有工具并拍平为单列表。首页在未筛选时按父级分组，
    /// 搜索或分类筛选时使用扁平结果；描述、状态与原导航 Key 均保留。
    /// </summary>
    private void LoadTools()
    {
        _allItems = [];
        if (ServiceLocator.TryGetService<IMenuConfigurationService>(out var menuConfig) && menuConfig is not null)
        {
            var navCmd = NavigateCommand;
            foreach (var parent in menuConfig.GetMenuStructure())
            {
                if (parent.IsSeparator || string.IsNullOrEmpty(parent.Key)) continue;
                // 分类目录页只收录该父级菜单下属的工具。
                if (_groupKey is not null && parent.Key != _groupKey) continue;

                var category = ResolveHeader(parent.MenuHeader) ?? parent.Key ?? string.Empty;

                // 一级条目若无子项（如「控件示例」），本身即一个可打开的页面，直接作为工具卡片展示；
                // 首页自身（Introduction）排除，避免自引用。
                if (parent.Children.Count == 0)
                {
                    if (!string.IsNullOrEmpty(parent.Key) && parent.Key != "Introduction")
                    {
                        _allItems.Add(new ToolItem
                        {
                            Name = category,
                            Key = parent.Key,
                            GroupKey = parent.Key,
                            Category = category,
                            Description = string.IsNullOrWhiteSpace(parent.Description) ? null : parent.Description,
                            IconName = string.IsNullOrWhiteSpace(parent.MenuIconName)
                                ? FallbackIcons.For(parent.Key)
                                : parent.MenuIconName,
                            Status = parent.Status,
                            NavigateCommand = navCmd
                        });
                    }
                    continue;
                }

                foreach (var child in parent.Children)
                {
                    if (child.IsSeparator || string.IsNullOrEmpty(child.Key)) continue;
                    var name = ResolveHeader(child.MenuHeader) ?? child.Key ?? string.Empty;
                    _allItems.Add(new ToolItem
                    {
                        Name = name,
                        Key = child.Key!,
                        GroupKey = parent.Key,
                        Category = category,
                        Description = !string.IsNullOrWhiteSpace(child.Description)
                            ? child.Description
                            : string.Equals(category, name, StringComparison.Ordinal) ? null : category,
                        IconName = string.IsNullOrWhiteSpace(child.MenuIconName)
                            ? FallbackIcons.For(child.Key)
                            : child.MenuIconName,
                        Status = child.Status,
                        NavigateCommand = navCmd
                    });
                }
            }
        }

        RefreshCategories();
        ApplyFilter();
    }

    private string? ResolveHeader(string? header)
    {
        if (string.IsNullOrEmpty(header)) return header;
        return _localizationService?.GetString(header) ?? header;
    }

    private void ApplyFilter()
    {
        var snapshot = ToolCatalogLogic.Build(
            _allItems,
            SearchText,
            SelectedCategory?.GroupKey,
            groupWhenUnfiltered: ShowWelcome);

        FilteredItems = snapshot.Items;
        ToolGroups.Clear();
        if (snapshot.IsGroupedView)
        {
            foreach (var group in snapshot.Groups)
            {
                group.CountText = Format("HOME_GROUP_COUNT", "{0} tools", group.Count);
                ToolGroups.Add(group);
            }
        }

        ShowGroups = ToolGroups.Count > 0;
        ShowFlatTools = snapshot.Items.Count > 0 && !ShowGroups;
        HasTools = snapshot.TotalCount > 0;
        HasVisibleTools = snapshot.Items.Count > 0;
        ShowAllToolsHeader = HasTools;
        ShowDiscoverMore = ShowWelcome && HasTools && !HasActiveFilters;

        HasNoResults = snapshot.HasNoResults;
        HasNoTools = snapshot.HasNoTools;
        HasSearchNoResults = snapshot.HasSearchNoResults;
        HasFilterNoResults = snapshot.HasFilterNoResults;
        ShowEmptyState = snapshot.EmptyState != ToolCatalogEmptyState.None;
        ShowEmptyClearFiltersAction = HasNoResults;
        ShowEmptyPluginAction = HasNoTools;

        EmptyTitle = HasNoTools
            ? L("HOME_NO_TOOLS", "No tools installed yet")
            : HasSearchNoResults
                ? L("HOME_NO_SEARCH_RESULTS_TITLE", "No matching tools")
                : L("HOME_FILTER_NO_RESULTS_TITLE", "No tools in this category");
        EmptyDescription = HasNoTools
            ? L("HOME_NO_TOOLS_DESCRIPTION", "Install a plugin to add your first tools. They will appear here automatically.")
            : HasSearchNoResults
                ? L("HOME_NO_SEARCH_RESULTS_DESCRIPTION", "Try another tool name, keyword or category.")
                : L("HOME_FILTER_NO_RESULTS_DESCRIPTION", "This category has no tools matching the current filters. Clear them to see all tools.");
        EmptyActionText = HasNoTools ? OpenPluginsText : L("HOME_CLEAR_FILTERS", "Clear filters");

        ToolCountText = Format(
            "HOME_TOOL_COUNT",
            "{0} of {1} tools",
            snapshot.Items.Count,
            snapshot.TotalCount);

        OnPropertyChanged(nameof(HasActiveFilters));
        RefreshRecentItems();
    }

    /// <summary>
    /// 按工具所属分组重建分类筛选标签。首项固定为「全部」，
    /// 分类数不足三个时不展示筛选行（参考 DevToys 首页分类过滤器）。
    /// </summary>
    private void RefreshCategories()
    {
        var previousGroupKey = SelectedCategory?.GroupKey;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var item in _allItems)
        {
            var key = item.GroupKey ?? string.Empty;
            if (counts.TryAdd(key, 1))
            {
                order.Add(key);
                titles[key] = item.Category;
            }
            else
            {
                counts[key]++;
            }
        }

        _updatingCategories = true;
        try
        {
            Categories.Clear();
            if (ShowWelcome)
            {
                Categories.Add(new ToolCategoryItem
                {
                    GroupKey = null,
                    Title = L("HOME_ALL_CATEGORIES", "All tools"),
                    Count = _allItems.Count
                });
            }

            foreach (var key in order)
            {
                Categories.Add(new ToolCategoryItem
                {
                    GroupKey = key,
                    Title = titles[key],
                    Count = counts[key]
                });
            }

            ShowCategories = ShowWelcome && Categories.Count > 2;
            SelectedCategory = previousGroupKey is null
                ? Categories.FirstOrDefault()
                : Categories.FirstOrDefault(category => category.GroupKey == previousGroupKey)
                  ?? Categories.FirstOrDefault();
        }
        finally
        {
            _updatingCategories = false;
        }
    }

    /// <summary>刷新「最近使用」：仅首页且未筛选时展示，最多六项。</summary>
    private void RefreshRecentItems()
    {
        if (!ShowWelcome || HasActiveFilters || _allItems.Count == 0 || _navigationService is null)
        {
            RecentItems = [];
            HasRecentTools = false;
            return;
        }

        RecentItems = ToolCatalogLogic.SelectRecent(
            _allItems,
            _navigationService.GetRecentNavigationKeys());
        HasRecentTools = RecentItems.Count > 0;
    }

    private void RefreshLocalizedText()
    {
        WelcomeTitle = _groupKey is null
            ? L("HOME_WELCOME_TITLE", "Welcome to LYBox")
            : ResolveGroupTitle(_groupKey);
        WelcomeDescription = L(
            "HOME_DESCRIPTION",
            "Your everyday tools, together in one place. Discover, open and manage your extensions.");
        AllToolsTitle = L("HOME_ALL_TOOLS_TITLE", "All tools");
        ToolsSectionTitle = ShowWelcome ? AllToolsTitle : WelcomeTitle ?? string.Empty;
        DiscoverMoreText = L("HOME_DISCOVER_MORE", "Discover more plugins");
        OpenPluginsText = L("HOME_OPEN_PLUGIN_MANAGEMENT", "Open Plugin Management");

        // 分类标题、计数、空状态与所有 VM 文案随语言/菜单变更整体刷新。
        RefreshCategories();
        ApplyFilter();
    }

    private string L(string key, string fallback)
        => _localizationService?.GetString(key, fallback) ?? fallback;

    private string Format(string key, string fallback, params object[] args)
    {
        var format = L(key, fallback);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, format, args);
        }
        catch (FormatException)
        {
            return string.Format(CultureInfo.CurrentCulture, fallback, args);
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        SelectedCategory = Categories.FirstOrDefault();
        ApplyFilter();
    }

    [RelayCommand]
    private void OpenPlugins()
    {
        WeakReferenceMessenger.Default.Send("PluginManagement", "JumpTo");
    }

    [RelayCommand]
    private void Navigate(string key)
    {
        WeakReferenceMessenger.Default.Send(key, "JumpTo");
    }

    public void RefreshGroups()
    {
        LoadTools();
    }
}

/// <summary>
/// 单个工具项（首页卡片数据源）
/// </summary>
public sealed class ToolItem
{
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;

    /// <summary>所属分组（分类）名称，作为卡片次级描述的兜底。</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>所属父级菜单 Key，用于分类筛选匹配（不随语言变化）。</summary>
    public string? GroupKey { get; set; }

    public string? Description { get; set; }

    /// <summary>卡片图标资源键（Fluent 图标名）。</summary>
    public string? IconName { get; set; }

    public string? Status { get; set; }

    /// <summary>
    /// 导航命令（由 ViewModel 注入）
    /// </summary>
    public System.Windows.Input.ICommand? NavigateCommand { get; set; }
}

/// <summary>
/// 首页分类筛选标签（「全部」或某个工具分组）。
/// </summary>
public sealed class ToolCategoryItem
{
    /// <summary>父级菜单 Key；null 表示「全部」。</summary>
    public string? GroupKey { get; init; }

    public string Title { get; init; } = string.Empty;

    public int Count { get; init; }

    /// <summary>标签上的计数文案。</summary>
    public string CountText => Count.ToString();
}
