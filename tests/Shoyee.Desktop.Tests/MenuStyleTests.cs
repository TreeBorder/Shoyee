using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Shoyee.Desktop;
using Shoyee.Desktop.ViewModels;
using Shoyee.Desktop.Views;
using Xunit;

namespace Shoyee.Desktop.Tests;

/// <summary>
/// 右键菜单必须跟主题的浮层同一套（Panel 底、1px 边框、12 圆角、菜单项 8 圆角、12.5 号字）——
/// Fluent 默认菜单是系统灰 + 4 圆角，和本主题不搭。这里直接断言算出来的属性值，
/// 改选择器或换主题资源失效会立刻红。
///
/// 两个坑：ContextMenu **要 Open 之后**才挂进样式树（关着时属性全是默认值）；
/// 主题色在 <c>Resources.ThemeDictionaries</c> 里，<c>TryFindResource</c> 查不到。
/// </summary>
[Collection("Avalonia")]
public sealed class MenuStyleTests
{
    public MenuStyleTests()
    {
        if (Application.Current is null)
        {
            AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia()
                .SetupWithoutStarting();
        }
    }

    [Fact]
    public void 右键菜单_容器跟着主题浮层走()
    {
        var window = ShowMainWindow();
        ContextMenu? menu = null;
        try
        {
            var list = window.GetVisualDescendants().OfType<ListBox>()
                .First(box => string.Equals(box.Name, "SessionList", StringComparison.Ordinal));
            menu = Assert.IsType<ContextMenu>(list.ContextMenu);

            // 关着时还没挂进样式树，先开
            menu.Open();

            Assert.Equal(12, menu.CornerRadius.TopLeft);
            Assert.Equal(1, menu.BorderThickness.Left);
            Assert.Equal(6, menu.Padding.Left);
            Assert.Equal(5, menu.Padding.Top);
            Assert.Equal(12.5, menu.FontSize);
            Assert.Equal(140, menu.MinWidth);
            Assert.Equal(Brush(window, "PanelBrush"), menu.Background);
            Assert.Equal(Brush(window, "BorderBrush"), menu.BorderBrush);
            Assert.Equal(Brush(window, "TextDimBrush"), menu.Foreground);

            // 危险项自己写了颜色：local value 必须压过主题样式，不能被 hover 规则改掉
            var items = menu.Items.OfType<MenuItem>().ToList();
            Assert.Equal(3, items.Count);
            Assert.Equal(Brush(window, "DangerBrush"), items[^1].Foreground);
        }
        finally
        {
            menu?.Close();
            window.Close();
        }
    }

    [Fact]
    public void 菜单项_悬停高亮改的是模板里的LayoutRoot()
    {
        var item = new MenuItem { Header = "置顶" };
        var host = new Window
        {
            Width = 320,
            Height = 200,
            Content = new StackPanel { Children = { item } },
        };
        host.Show();

        var root = item.GetVisualDescendants().OfType<Border>()
            .First(border => string.Equals(border.Name, "PART_LayoutRoot", StringComparison.Ordinal));

        Assert.Equal(10, item.Padding.Left);
        Assert.Equal(8, item.CornerRadius.TopLeft);
        Assert.Equal(12.5, item.FontSize);
        Assert.Equal(Brush(host, "TextDimBrush"), item.Foreground);
        Assert.Equal(Colors.Transparent, ColorOf(root.Background));

        // Avalonia 用 :selected 表示「指到的那一项」；置上伪类后高亮必须落到模板里的根 Border
        ((IPseudoClasses)item.Classes).Set(":selected", true);
        Assert.Equal(Brush(host, "CardHoverBrush"), root.Background);
        Assert.Equal(Brush(host, "TextBrush"), item.Foreground);

        ((IPseudoClasses)item.Classes).Set(":selected", false);
        Assert.Equal(Colors.Transparent, ColorOf(root.Background));
        host.Close();
    }

    private static Window ShowMainWindow()
    {
        var window = new MainWindow
        {
            DataContext = new MainViewModel(),
            Width = 1200,
            Height = 800,
        };
        window.Show();
        return window;
    }

    /// <summary>
    /// 取主题色的解析结果：主题色在 <c>Resources.ThemeDictionaries</c> 里，
    /// <c>TryFindResource</c> 查不到，只能真开一个控件让它自己用 <c>DynamicResource</c> 解析。
    /// </summary>
    /// <summary>
    /// 取主题色的解析结果。两处都可能有：<see cref="AppearanceService"/> 会在运行时把中性底色
    /// 重写进 <c>Application.Resources</c>（盖住 App.axaml 的 ThemeDictionaries），
    /// 强调色之外的键才留在 ThemeDictionaries 里按变体分键。
    /// </summary>
    private static IBrush Brush(Control host, string key)
    {
        var resources = Application.Current!.Resources;
        if (resources.TryGetValue(key, out var runtime))
        {
            return Assert.IsAssignableFrom<IBrush>(runtime);
        }

        var variant = host.ActualThemeVariant ?? ThemeVariant.Dark;
        Assert.True(resources.ThemeDictionaries.TryGetValue(variant, out var provider), $"没有 {variant} 主题字典");
        var dictionary = Assert.IsAssignableFrom<ResourceDictionary>(provider);
        Assert.True(dictionary.TryGetValue(key, out var value), $"{variant} 里缺资源 {key}");
        return Assert.IsAssignableFrom<IBrush>(value);
    }

    private static Color ColorOf(IBrush? brush)
        => brush is ISolidColorBrush solid ? solid.Color : Colors.Transparent;
}
