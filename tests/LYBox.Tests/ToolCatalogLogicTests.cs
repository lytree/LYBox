using LYBox.Layout.Core.ViewModels;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests;

public sealed class ToolCatalogLogicTests
{
    [Test]
    public async Task Unfiltered_catalog_groups_by_parent_and_counts_tools()
    {
        var items = new[]
        {
            Tool("JSON", "json", "Dev", "dev", "Format JSON"),
            Tool("XML", "xml", "Dev", "dev", null),
            Tool("Clock", "clock", "Time", "time", null)
        };

        var snapshot = ToolCatalogLogic.Build(items, null, null, groupWhenUnfiltered: true);

        await Assert.That(snapshot.IsGroupedView).IsTrue();
        await Assert.That(snapshot.Groups.Count).IsEqualTo(2);
        await Assert.That(snapshot.Groups[0].Title).IsEqualTo("Dev");
        await Assert.That(snapshot.Groups[0].Count).IsEqualTo(2);
        await Assert.That(snapshot.Items.Count).IsEqualTo(3);
        await Assert.That(snapshot.EmptyState).IsEqualTo(ToolCatalogEmptyState.None);
    }

    [Test]
    public async Task Search_and_category_filter_match_description_and_group_key()
    {
        var items = new[]
        {
            Tool("JSON", "json", "Dev", "dev", "Format JSON"),
            Tool("Clock", "clock", "Time", "time", "Current time")
        };

        var description = ToolCatalogLogic.Build(items, "format", null, groupWhenUnfiltered: true);
        var category = ToolCatalogLogic.Build(items, null, "time", groupWhenUnfiltered: true);
        var noResults = ToolCatalogLogic.Build(items, "missing", "time", groupWhenUnfiltered: true);

        await Assert.That(description.Items.Single().Key).IsEqualTo("json");
        await Assert.That(description.IsGroupedView).IsFalse();
        await Assert.That(category.Items.Single().Key).IsEqualTo("clock");
        await Assert.That(noResults.EmptyState).IsEqualTo(ToolCatalogEmptyState.NoResults);
        await Assert.That(noResults.HasSearchNoResults).IsTrue();
    }

    [Test]
    public async Task Empty_states_distinguish_no_tools_from_filter_without_results()
    {
        var noTools = ToolCatalogLogic.Build([], null, null, true);
        var filtered = ToolCatalogLogic.Build([Tool("JSON", "json", "Dev", "dev", null)], null, "time", true);

        await Assert.That(noTools.EmptyState).IsEqualTo(ToolCatalogEmptyState.NoTools);
        await Assert.That(noTools.HasNoTools).IsTrue();
        await Assert.That(filtered.EmptyState).IsEqualTo(ToolCatalogEmptyState.NoResults);
        await Assert.That(filtered.HasFilterNoResults).IsTrue();
        await Assert.That(filtered.HasSearchNoResults).IsFalse();
    }

    [Test]
    public async Task Recent_selection_preserves_history_order_and_skips_missing_keys()
    {
        var items = new[] { Tool("JSON", "json", "Dev", "dev", null), Tool("Clock", "clock", "Time", "time", null) };

        var recent = ToolCatalogLogic.SelectRecent(items, ["missing", "clock", "json", "clock"], 6);

        await Assert.That(recent.Select(item => item.Key).SequenceEqual(["clock", "json"])).IsTrue();
    }

    private static ToolItem Tool(string name, string key, string category, string groupKey, string? description) => new()
    {
        Name = name,
        Key = key,
        Category = category,
        GroupKey = groupKey,
        Description = description
    };
}
