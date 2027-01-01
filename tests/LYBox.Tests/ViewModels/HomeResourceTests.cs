using System.Xml.Linq;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests.ViewModels;

public sealed class HomeResourceTests
{
    private static readonly string[] RequiredKeys =
    [
        "HOME_WELCOME_TITLE",
        "HOME_DESCRIPTION",
        "HOME_ALL_TOOLS_TITLE",
        "HOME_TOOL_COUNT",
        "HOME_GROUP_COUNT",
        "HOME_NO_TOOLS",
        "HOME_NO_TOOLS_DESCRIPTION",
        "HOME_NO_SEARCH_RESULTS_TITLE",
        "HOME_NO_SEARCH_RESULTS_DESCRIPTION",
        "HOME_FILTER_NO_RESULTS_TITLE",
        "HOME_FILTER_NO_RESULTS_DESCRIPTION",
        "HOME_CLEAR_FILTERS",
        "HOME_OPEN_PLUGIN_MANAGEMENT",
        "HOME_DISCOVER_MORE",
        "HOME_RECENT_TOOLS"
    ];

    [Test]
    public async Task Home_resource_keys_exist_and_are_non_empty_in_english_and_chinese()
    {
        var root = FindRepositoryRoot();
        var resourceDirectory = Path.Combine(
            root,
            "src",
            "Layout",
            "LYBox.Layout.Core",
            "Resources");

        foreach (var fileName in new[] { "Strings.resx", "Strings.zh-CN.resx" })
        {
            var document = XDocument.Load(Path.Combine(resourceDirectory, fileName));
            var values = document.Descendants("data")
                .Where(element => element.Attribute("name") is not null)
                .GroupBy(element => element.Attribute("name")!.Value)
                .ToDictionary(
                    group => group.Key,
                    group => group.Elements("value").FirstOrDefault()?.Value?.Trim() ?? string.Empty,
                    StringComparer.Ordinal);

            var missingKeys = RequiredKeys.Where(key => !values.ContainsKey(key)).ToArray();
            var emptyKeys = RequiredKeys
                .Where(key => values.TryGetValue(key, out var value) && string.IsNullOrWhiteSpace(value))
                .ToArray();

            await Assert.That(missingKeys).IsEmpty();
            await Assert.That(emptyKeys).IsEmpty();
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from test output directory.");
    }
}
