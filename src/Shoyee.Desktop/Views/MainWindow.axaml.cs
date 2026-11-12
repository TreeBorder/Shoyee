using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Shoyee.Desktop.ViewModels;
using Shoyee.Desktop.ViewModels.Items;

namespace Shoyee.Desktop.Views;

/// <summary>主窗口：自绘标题区（40px）+ 左侧菜单/对话列表 + 右侧内容；设置是独立窗口。</summary>
public partial class MainWindow : Window
{
    private SettingsWindow? _settingsWindow;
    private ImportWindow? _importWindow;

    /// <summary>创建窗口。</summary>
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => ClipboardService.Attach(Clipboard);
        SessionList.PointerPressed += OnSessionListPointerPressed;
    }

    /// <inheritdoc />
    protected override void OnDataContextChanged(EventArgs e)
    {
        if (DataContext is MainViewModel previous)
        {
            previous.SettingsRequested -= OnSettingsRequested;
            previous.ImportRequested -= OnImportRequested;
        }

        base.OnDataContextChanged(e);

        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SettingsRequested += OnSettingsRequested;
            viewModel.ImportRequested += OnImportRequested;
        }
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.SettingsRequested -= OnSettingsRequested;
            viewModel.ImportRequested -= OnImportRequested;
            _ = viewModel.ShutdownAsync();
        }

        _settingsWindow?.Close();
        _importWindow?.Close();
        base.OnClosed(e);
    }

    private void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow { DataContext = DataContext };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show(this);
    }

    private void OnImportRequested(object? sender, EventArgs e)
    {
        if (_importWindow is { IsVisible: true })
        {
            _importWindow.Activate();
            return;
        }

        _importWindow = new ImportWindow { DataContext = DataContext };
        _importWindow.Closed += (_, _) => _importWindow = null;
        _importWindow.Show(this);
    }

    /// <summary>
    /// 右键先把那一行选中：右键菜单的命令都作用在 <c>SelectedSession</c> 上，
    /// 不选中就会操作到上一次点开的会话。
    /// </summary>
    private void OnSessionListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SessionList).Properties.IsRightButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source
            && source.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() is { } item
            && item.DataContext is SessionItem session)
        {
            SessionList.SelectedItem = session;
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }
}
