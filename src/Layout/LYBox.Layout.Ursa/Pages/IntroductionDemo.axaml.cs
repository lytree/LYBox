using System;
using Avalonia.Controls;
using Avalonia;
using LYBox.Layout.Core.ViewModels;

namespace LYBox.Layout.Ursa.Pages;

public partial class IntroductionDemo : UserControl
{
    public IntroductionDemo()
    {
        InitializeComponent();
    }

    /// <summary>窄窗使用较小页边距；只处理视图尺寸，不改变导航或筛选状态。</summary>
    private void OnHomeContentSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width <= 0)
            return;

        HomeContent.Margin = e.NewSize.Width < 600
            ? new Thickness(16, 16, 16, 24)
            : new Thickness(24, 20, 24, 24);
    }
}

/// <summary>
/// 按可用宽度排列自适应卡片：与 UniformGrid 不同，行高由该行内容决定，
/// 长描述、状态徽标和窄窗换行不会被固定高度裁切，也不会产生卡片右边距溢出。
/// </summary>
public sealed class ToolCardPanel : Panel
{
    private const double MinimumCardWidth = 300;
    private const double Gap = 16;

    private static int GetColumns(double width) => double.IsFinite(width) && width > 0
        ? Math.Max(1, (int)Math.Floor((width + Gap) / (MinimumCardWidth + Gap)))
        : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0)
            return default;

        var width = double.IsFinite(availableSize.Width) ? Math.Max(0, availableSize.Width) : MinimumCardWidth;
        var columns = GetColumns(width);
        var cardWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        var rowHeights = new double[(Children.Count + columns - 1) / columns];

        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            child.Measure(new Size(cardWidth, double.PositiveInfinity));
            var row = index / columns;
            rowHeights[row] = Math.Max(rowHeights[row], child.DesiredSize.Height);
        }

        var height = 0d;
        foreach (var rowHeight in rowHeights)
            height += rowHeight;
        if (rowHeights.Length > 1)
            height += Gap * (rowHeights.Length - 1);

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = GetColumns(finalSize.Width);
        var cardWidth = Math.Max(0, (finalSize.Width - Gap * (columns - 1)) / columns);
        var rowHeights = new double[(Children.Count + columns - 1) / columns];

        for (var index = 0; index < Children.Count; index++)
        {
            var row = index / columns;
            rowHeights[row] = Math.Max(rowHeights[row], Children[index].DesiredSize.Height);
        }

        var y = 0d;
        for (var index = 0; index < Children.Count; index++)
        {
            var row = index / columns;
            var column = index % columns;
            if (column == 0 && row > 0)
            {
                y += rowHeights[row - 1] + Gap;
            }

            Children[index].Arrange(new Rect(column * (cardWidth + Gap), y, cardWidth, rowHeights[row]));
        }

        return finalSize;
    }
}
