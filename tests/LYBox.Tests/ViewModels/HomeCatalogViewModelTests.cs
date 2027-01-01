using CommunityToolkit.Mvvm.Messaging;
using LYBox.Layout.Core.ViewModels;
using TUnit.Assertions;
using TUnit.Core;

namespace LYBox.Tests.ViewModels;

/// <summary>首页 VM 可在未初始化 ServiceLocator 时构造；此测试只验证不依赖菜单服务的命令契约。</summary>
public sealed class HomeCatalogViewModelTests
{
    [Test]
    public async Task ClearFilters_clears_search_and_restores_all_category()
    {
        using var viewModel = new IntroductionDemoViewModel();
        viewModel.SearchText = "not-a-real-tool";

        viewModel.ClearFiltersCommand.Execute(null);

        await Assert.That(viewModel.SearchText).IsNullOrEmpty();
        await Assert.That(viewModel.HasActiveFilters).IsFalse();
        await Assert.That(viewModel.SelectedCategory?.GroupKey).IsNull();
        await Assert.That(viewModel.ToolGroups.Count).IsEqualTo(0);
    }

    [Test]
    public async Task OpenPlugins_sends_exact_jump_message_and_token()
    {
        var recipient = new JumpMessageProbe();
        WeakReferenceMessenger.Default.Register<JumpMessageProbe, string, string>(
            recipient,
            "JumpTo",
            static (probe, message) => probe.Messages.Add(message));

        try
        {
            using var viewModel = new IntroductionDemoViewModel();
            viewModel.OpenPluginsCommand.Execute(null);

            await Assert.That(recipient.Messages.Count).IsGreaterThanOrEqualTo(1);
            await Assert.That(recipient.Messages).Contains("PluginManagement");
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }
    }

    private sealed class JumpMessageProbe
    {
        public List<string> Messages { get; } = [];
    }
}
