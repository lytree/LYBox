using System;
using System.Collections.Generic;
using System.Linq;

namespace LYBox.Layout.Core.ViewModels;

/// <summary>首页目录当前的空状态。三种状态互斥，便于视图选择唯一的引导面板。</summary>
public enum ToolCatalogEmptyState
{
    None,
    NoTools,
    NoResults,
}

/// <summary>一次筛选/分组计算的不可变结果。</summary>
public sealed class ToolCatalogSnapshot
{
    public required IReadOnlyList<ToolItem> Items { get; init; }

    public required IReadOnlyList<ToolCatalogGroup> Groups { get; init; }

    public int TotalCount { get; init; }

    public bool HasActiveFilters { get; init; }

    public bool IsSearching { get; init; }

    public bool HasCategoryFilter { get; init; }

    public bool IsGroupedView { get; init; }

    public ToolCatalogEmptyState EmptyState { get; init; }

    public bool HasNoTools => EmptyState == ToolCatalogEmptyState.NoTools;

    public bool HasNoResults => EmptyState == ToolCatalogEmptyState.NoResults;

    /// <summary>有关键字且无匹配；同时选择分类时仍优先显示搜索空状态。</summary>
    public bool HasSearchNoResults => HasNoResults && IsSearching;

    /// <summary>仅按分类筛选且该分类暂无匹配项。</summary>
    public bool HasFilterNoResults => HasNoResults && !IsSearching && HasCategoryFilter;
}

/// <summary>
/// 不依赖 Avalonia、本地化或 ServiceLocator 的目录筛选/分组逻辑。
/// 调用方提供已从菜单拍平的工具，保证搜索、分类和分组规则可重复测试。
/// </summary>
public static class ToolCatalogLogic
{
    public static ToolCatalogSnapshot Build(
        IEnumerable<ToolItem> source,
        string? searchText,
        string? categoryGroupKey,
        bool groupWhenUnfiltered)
    {
        ArgumentNullException.ThrowIfNull(source);

        var allItems = source as IReadOnlyList<ToolItem> ?? source.ToArray();
        var isSearching = !string.IsNullOrWhiteSpace(searchText);
        var hasCategoryFilter = categoryGroupKey is not null;
        var hasActiveFilters = isSearching || hasCategoryFilter;

        IEnumerable<ToolItem> query = allItems;
        if (hasCategoryFilter)
            query = query.Where(item => item.GroupKey == categoryGroupKey);

        if (isSearching)
        {
            var keyword = searchText!.Trim();
            query = query.Where(item =>
                item.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || item.Key.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || item.Category.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(item.Description)
                    && item.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
        }

        var items = query.ToArray();
        var isGroupedView = groupWhenUnfiltered && !hasActiveFilters && items.Length > 0;
        var groups = isGroupedView ? BuildGroups(items) : [];
        var emptyState = allItems.Count == 0
            ? ToolCatalogEmptyState.NoTools
            : items.Length == 0 && hasActiveFilters
                ? ToolCatalogEmptyState.NoResults
                : ToolCatalogEmptyState.None;

        return new ToolCatalogSnapshot
        {
            Items = items,
            Groups = groups,
            TotalCount = allItems.Count,
            HasActiveFilters = hasActiveFilters,
            IsSearching = isSearching,
            HasCategoryFilter = hasCategoryFilter,
            IsGroupedView = isGroupedView,
            EmptyState = emptyState,
        };
    }

    /// <summary>按父级菜单首次出现的顺序建立分组，避免语言切换后组顺序跳动。</summary>
    public static IReadOnlyList<ToolCatalogGroup> BuildGroups(IEnumerable<ToolItem> items)
    {
        var order = new List<string>();
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var grouped = new Dictionary<string, List<ToolItem>>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            var key = GetGroupIdentity(item);
            if (!grouped.TryGetValue(key, out var tools))
            {
                tools = [];
                grouped.Add(key, tools);
                order.Add(key);
                titles[key] = item.Category;
            }

            tools.Add(item);
        }

        return order.Select(key => new ToolCatalogGroup
        {
            GroupKey = key,
            Title = titles[key],
            Tools = grouped[key],
            Count = grouped[key].Count,
            CountText = grouped[key].Count.ToString(),
        }).ToArray();
    }

    /// <summary>按最近访问 Key 的顺序选出仍存在的工具，最多返回 <paramref name="maximumCount"/> 项。</summary>
    public static IReadOnlyList<ToolItem> SelectRecent(
        IEnumerable<ToolItem> source,
        IEnumerable<string> recentKeys,
        int maximumCount = 6)
    {
        if (maximumCount <= 0)
            return [];

        var byKey = source
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ToolItem>();

        foreach (var key in recentKeys)
        {
            if (!seen.Add(key))
                continue;
            if (byKey.TryGetValue(key, out var item))
                result.Add(item);
            if (result.Count == maximumCount)
                break;
        }

        return result;
    }

    public static string GetGroupIdentity(ToolItem item)
        => string.IsNullOrWhiteSpace(item.GroupKey) ? item.Category : item.GroupKey!;
}

/// <summary>首页分组标题及组内工具。</summary>
public sealed class ToolCatalogGroup
{
    public string GroupKey { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public IReadOnlyList<ToolItem> Tools { get; init; } = [];

    public int Count { get; init; }

    /// <summary>由 ViewModel 按当前语言格式化后的组计数。</summary>
    public string CountText { get; set; } = string.Empty;
}
