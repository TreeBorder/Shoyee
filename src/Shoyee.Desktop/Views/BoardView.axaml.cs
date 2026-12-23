using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Shoyee.Desktop.ViewModels.Board;
using Shoyee.Desktop.ViewModels.Items;

namespace Shoyee.Desktop.Views;

/// <summary>任务看板页：左侧筛选与任务列表 + 右侧任务详情（只读）。</summary>
public partial class BoardView : UserControl
{
    /// <summary>创建视图。</summary>
    public BoardView()
    {
        InitializeComponent();
        StatusCombo.ContainerPrepared += OnFilterContainerPrepared;
        EmployeeCombo.ContainerPrepared += OnFilterContainerPrepared;
    }

    private void ProjectOption_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BoardFilterOption option }
            && DataContext is BoardViewModel viewModel)
        {
            viewModel.SelectProject(option);
            ProjectButton.Flyout?.Hide();
        }
    }

    /// <summary>分割线项不可选中 / 不可聚焦。</summary>
    private static void OnFilterContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (e.Container is not ComboBoxItem item)
        {
            return;
        }

        var isSeparator = item.DataContext switch
        {
            BoardFilterOption option => option.IsSeparator,
            BoardStatusFilter filter => filter.IsSeparator,
            _ => false,
        };

        // 容器会被复用：非分割项必须显式恢复可用，否则复用后永远点不动。
        item.IsEnabled = !isSeparator;
        item.Focusable = !isSeparator;
    }

    /// <summary>⌘⇧C / Ctrl+Shift+C 复制当前选中任务的 id（普通复制不受影响）。</summary>
    /// <param name="e">按键事件。</param>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled
            || e.Key != Key.C
            || !e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            || (!e.KeyModifiers.HasFlag(KeyModifiers.Meta) && !e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            return;
        }

        if (DataContext is BoardViewModel { SelectedTask.Id: { Length: > 0 } id })
        {
            _ = ClipboardService.SetTextAsync(id);
            e.Handled = true;
        }
    }

    private void CopyId_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is BoardViewModel { SelectedTask.Id: { Length: > 0 } id })
        {
            _ = ClipboardService.SetTextAsync(id);
        }
    }
}
