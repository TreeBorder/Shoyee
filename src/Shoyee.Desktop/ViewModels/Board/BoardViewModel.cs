using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Shoyee.Client.Rpc;
using Shoyee.Contracts.Dtos;
using Shoyee.Desktop.Rpc;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>
/// 任务看板页（只读）：上方筛选条，左侧任务列表，右侧选中任务的详情。
///
/// 数据走工作连接的 <c>board.meta</c> / <c>board.tasks</c> / <c>board.task</c>；
/// 只有 daemon 声明了 <c>board</c> 能力位时才在左侧导航露出入口（见 <see cref="MainViewModel.IsBoardAvailable"/>）。
/// 时间 / 项目 / 员工过滤交给服务端，状态与搜索是客户端过滤，排序也在客户端完成。
/// </summary>
public partial class BoardViewModel : ViewModelBase
{
    /// <summary>单页条数（board.tasks 上限 100）。</summary>
    private const int PageSize = 100;

    /// <summary>自动翻页的保护上限：最多把这么多条任务装进列表。</summary>
    private const int MaxItems = 2000;

    private readonly Dictionary<string, BoardEmployeeDto> _employees = new(StringComparer.Ordinal);
    private readonly BoardTimeFilter _defaultTimeFilter;
    private readonly BoardSortOption _defaultSortOption;

    private IBoardGateway? _gateway;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _detailCts;
    private BoardStatusFilter? _lastStatusFilter;
    private BoardFilterOption? _lastProject;
    private BoardFilterOption? _lastEmployee;
    private bool _metaLoaded;
    private bool _hasLoaded;
    private bool _suppressFilterRefresh;

    /// <summary>初始化筛选 / 排序下拉与默认选中项。</summary>
    public BoardViewModel()
    {
        StatusFilters.Add(new BoardStatusFilter(null, "全部"));
        StatusFilters.Add(BoardStatusFilter.Separator());
        foreach (var status in BoardText.ColumnOrder)
        {
            StatusFilters.Add(new BoardStatusFilter(status, BoardText.ColumnTitle(status)));
        }

        ProjectOptions.Add(new BoardFilterOption(null, "全部项目", count: 0));
        ProjectOptions.Add(new BoardFilterOption(null, "未纳入项目", isUnassigned: true, count: 0));
        ProjectOptions.Add(BoardFilterOption.Separator());
        EmployeeOptions.Add(new BoardFilterOption(null, "全部员工"));
        EmployeeOptions.Add(BoardFilterOption.Separator());

        TimeFilters.Add(new BoardTimeFilter("today", "今天"));
        TimeFilters.Add(new BoardTimeFilter("7d", "近 7 天"));
        TimeFilters.Add(new BoardTimeFilter("30d", "近 30 天"));
        TimeFilters.Add(new BoardTimeFilter("90d", "近 90 天"));
        TimeFilters.Add(new BoardTimeFilter("all", "全部"));
        _defaultTimeFilter = TimeFilters[2];

        SortOptions.Add(new BoardSortOption("updated", "更新时间"));
        SortOptions.Add(new BoardSortOption("created", "创建时间"));
        SortOptions.Add(new BoardSortOption("due", "截止时间"));
        SortOptions.Add(new BoardSortOption("priority", "优先级"));
        _defaultSortOption = SortOptions.First(option => option.Key == "created");

        _suppressFilterRefresh = true;
        SelectedStatusFilter = StatusFilters[0];
        SelectedProject = ProjectOptions[0];
        SelectedEmployee = EmployeeOptions[0];
        SelectedTimeFilter = _defaultTimeFilter;
        SelectedSortOption = _defaultSortOption;
        SortDescending = true;
        _suppressFilterRefresh = false;
    }

    /// <summary>当前是否连着 daemon。</summary>
    public bool IsLive => _gateway is { IsConnected: true };

    /// <summary>本次加载到的全部任务（排序后）；客户端过滤以它为源。</summary>
    public ObservableCollection<BoardTaskItem> AllTasks { get; } = [];

    /// <summary>当前绑定到左侧列表的任务（状态 / 搜索过滤后）。</summary>
    public ObservableCollection<BoardTaskItem> Tasks { get; } = [];

    /// <summary>状态筛选（数量按本次加载到的任务统计）。</summary>
    public ObservableCollection<BoardStatusFilter> StatusFilters { get; } = [];

    /// <summary>项目下拉；第一项是「全部项目」。</summary>
    public ObservableCollection<BoardFilterOption> ProjectOptions { get; } = [];

    /// <summary>员工下拉；第一项是「全部员工」。</summary>
    public ObservableCollection<BoardFilterOption> EmployeeOptions { get; } = [];

    /// <summary>时间下拉。</summary>
    public ObservableCollection<BoardTimeFilter> TimeFilters { get; } = [];

    /// <summary>排序依据下拉。</summary>
    public ObservableCollection<BoardSortOption> SortOptions { get; } = [];

    /// <summary>当前状态筛选。</summary>
    [ObservableProperty]
    public partial BoardStatusFilter? SelectedStatusFilter { get; set; }

    /// <summary>当前项目筛选（变化后重新拉 board.tasks）。</summary>
    [ObservableProperty]
    public partial BoardFilterOption? SelectedProject { get; set; }

    /// <summary>当前员工筛选（变化后重新拉 board.tasks）。</summary>
    [ObservableProperty]
    public partial BoardFilterOption? SelectedEmployee { get; set; }

    /// <summary>当前时间筛选（变化后重新拉 board.tasks）。</summary>
    [ObservableProperty]
    public partial BoardTimeFilter? SelectedTimeFilter { get; set; }

    /// <summary>当前排序依据（客户端排序）。</summary>
    [ObservableProperty]
    public partial BoardSortOption? SelectedSortOption { get; set; }

    /// <summary>是否降序（默认 true）。</summary>
    [ObservableProperty]
    public partial bool SortDescending { get; set; }

    /// <summary>搜索词（标题 / 编号 / 标签 / 项目，客户端过滤）。</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>是否正在拉快照。</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>最近一次错误（空 = 没有错误）。</summary>
    [ObservableProperty]
    public partial string ErrorText { get; set; } = "";

    /// <summary>符合服务端过滤条件的任务总数（可能大于本次加载条数）。</summary>
    [ObservableProperty]
    public partial int Total { get; set; }

    /// <summary>当前选中的任务。</summary>
    [ObservableProperty]
    public partial BoardTaskItem? SelectedTask { get; set; }

    /// <summary>选中任务的详情（<c>board.task</c>）。</summary>
    [ObservableProperty]
    public partial BoardTaskDetailItem? SelectedDetail { get; set; }

    /// <summary>是否有错误提示。</summary>
    public bool HasError => ErrorText.Length > 0;

    /// <summary>是否有选中任务。</summary>
    public bool HasSelection => SelectedTask is not null;

    /// <summary>列表里是否有任务。</summary>
    public bool HasTasks => Tasks.Count > 0;

    /// <summary>是否为空（加载完成后没有符合筛选条件的任务，且没有错误）。</summary>
    public bool IsEmpty => _hasLoaded && !IsLoading && !HasError && Tasks.Count == 0;

    /// <summary>服务端还有更多任务没加载（达到 2000 条保护上限）。</summary>
    public bool IsTruncated => _hasLoaded && Total > MaxItems && AllTasks.Count >= MaxItems;

    /// <summary>截断提示文案。</summary>
    public string TruncationText =>
        $"共 {Total} 条，最多加载 {MaxItems} 条；请缩小时间范围";

    /// <summary>升 / 降序按钮文案。</summary>
    public string SortDirectionLabel => SortDescending ? "降序 ↓" : "升序 ↑";

    /// <summary>列表上方的说明。</summary>
    public string HeaderSubtitle => _hasLoaded
        ? IsTruncated
            ? $"共 {Total} 个任务 · 已加载 {AllTasks.Count} 条"
            : $"共 {Total} 个任务"
        : "只读看板 · 任务由 Squad 提交，桌面只做查看";

    /// <summary>连上 daemon 后挂上网关并拉列表。</summary>
    /// <param name="gateway">看板 RPC 网关。</param>
    public void AttachGateway(IBoardGateway gateway)
    {
        if (ReferenceEquals(_gateway, gateway))
        {
            return;
        }

        DetachGateway();
        _gateway = gateway;
        OnPropertyChanged(nameof(IsLive));
        _ = RefreshAsync();
    }

    /// <summary>断开后摘掉网关（保留当前看板）。</summary>
    public void DetachGateway()
    {
        if (_gateway is null)
        {
            return;
        }

        _gateway = null;
        CancelLoads();
        OnPropertyChanged(nameof(IsLive));
    }

    /// <summary>连接状态变化后刷新 <see cref="IsLive"/>。</summary>
    public void NotifyConnectionChanged() => OnPropertyChanged(nameof(IsLive));

    /// <summary>切到看板时刷新一次（任务可能刚被同事提交或流转）。</summary>
    public void EnsureLoaded()
    {
        OnPropertyChanged(nameof(IsLive));
        if (_gateway is not { IsConnected: true })
        {
            return;
        }

        _ = RefreshAsync();
    }

    /// <summary>先拉一次 board.meta（失败不致命），再按当前项目 / 员工 / 时间过滤拉任务列表。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (_gateway is not { IsConnected: true } gateway)
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = cts;

        var selectedId = SelectedTask?.Id;
        IsLoading = true;
        ErrorText = "";
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(IsEmpty));

        try
        {
            await LoadMetaAsync(gateway, cts.Token).ConfigureAwait(true);

            var date = (SelectedTimeFilter ?? _defaultTimeFilter).GetDate(DateTime.UtcNow.Date);
            // 「未纳入项目」是客户端过滤，服务端不能传空值以外的项目条件
            var project = SelectedProject is { IsUnassigned: false } selectedProject
                ? selectedProject.Value
                : null;
            var employee = SelectedEmployee?.Value;

            // 自动翻页：606 条约 7 次本地 UDS 请求；先累加到局部列表，取消 / 出错时不留半截数据。
            var items = new List<BoardTaskDto>();
            var offset = 0;
            var total = 0;
            while (true)
            {
                var page = await gateway.GetTasksAsync(
                        new BoardListRequest(project, employee, date, null, PageSize, offset),
                        cts.Token)
                    .ConfigureAwait(true);

                total = page.Total;
                var pageItems = page.Items ?? [];
                items.AddRange(pageItems);

                if (pageItems.Count == 0)
                {
                    break;
                }

                offset += pageItems.Count;
                if (items.Count >= total || items.Count >= MaxItems)
                {
                    break;
                }
            }

            cts.Token.ThrowIfCancellationRequested();
            if (items.Count > MaxItems)
            {
                items = items.Take(MaxItems).ToList();
            }

            ApplyList(items, total);
            _hasLoaded = true;
            RestoreSelection(selectedId);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is DaemonUnavailableException or RpcClientException)
        {
            ErrorText = $"看板载入失败：{Describe(ex)}";
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
            }

            cts.Dispose();
            IsLoading = false;
            OnPropertyChanged(nameof(HasTasks));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HeaderSubtitle));
            OnPropertyChanged(nameof(IsTruncated));
            OnPropertyChanged(nameof(TruncationText));
            OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>点卡片：选中并拉详情。</summary>
    /// <param name="task">被点的任务。</param>
    [RelayCommand]
    private void SelectTask(BoardTaskItem? task) => SelectedTask = task;

    /// <summary>从项目 Flyout 选择项目（分割线忽略）。</summary>
    /// <param name="option">被点的项目选项。</param>
    public void SelectProject(BoardFilterOption option)
    {
        if (option.IsSeparator)
        {
            return;
        }

        SelectedProject = option;
    }

    /// <summary>切换升序 / 降序。</summary>
    [RelayCommand]
    private void ToggleSortDirection() => SortDescending = !SortDescending;

    /// <summary>清空筛选条件并重新拉任务列表。</summary>
    [RelayCommand]
    private async Task ClearFiltersAsync()
    {
        _suppressFilterRefresh = true;
        SelectedStatusFilter = StatusFilters[0];
        SearchText = "";
        SelectedProject = ProjectOptions[0];
        SelectedEmployee = EmployeeOptions[0];
        SelectedTimeFilter = _defaultTimeFilter;
        SelectedSortOption = _defaultSortOption;
        SortDescending = true;
        _suppressFilterRefresh = false;

        SortTasks();
        await RefreshAsync().ConfigureAwait(true);
    }

    partial void OnSelectedStatusFilterChanged(BoardStatusFilter? value)
    {
        if (value is null || value.IsSeparator)
        {
            SelectedStatusFilter = _lastStatusFilter
                                   ?? StatusFilters.First(filter => !filter.IsSeparator);
            return;
        }

        _lastStatusFilter = value;
        ApplyClientFilters();
    }

    partial void OnSearchTextChanged(string value) => ApplyClientFilters();

    partial void OnSelectedProjectChanged(BoardFilterOption? value)
    {
        if (value is null || value.IsSeparator)
        {
            _suppressFilterRefresh = true;
            SelectedProject = _lastProject ?? ProjectOptions[0];
            _suppressFilterRefresh = false;
            return;
        }

        _lastProject = value;
        OnServerFilterChanged();
    }

    partial void OnSelectedEmployeeChanged(BoardFilterOption? value)
    {
        if (value is null || value.IsSeparator)
        {
            _suppressFilterRefresh = true;
            SelectedEmployee = _lastEmployee ?? EmployeeOptions[0];
            _suppressFilterRefresh = false;
            return;
        }

        _lastEmployee = value;
        OnServerFilterChanged();
    }

    partial void OnSelectedTimeFilterChanged(BoardTimeFilter? value) => OnServerFilterChanged();

    partial void OnSelectedSortOptionChanged(BoardSortOption? value) => SortTasks();

    partial void OnSortDescendingChanged(bool value)
    {
        OnPropertyChanged(nameof(SortDirectionLabel));
        SortTasks();
    }

    partial void OnSelectedTaskChanged(BoardTaskItem? value)
    {
        foreach (var item in AllTasks)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        SelectedDetail = null;
        OnPropertyChanged(nameof(HasSelection));
        _ = LoadDetailAsync(value);
    }

    partial void OnTotalChanged(int value)
    {
        OnPropertyChanged(nameof(HeaderSubtitle));
        OnPropertyChanged(nameof(IsTruncated));
        OnPropertyChanged(nameof(TruncationText));
    }

    private void OnServerFilterChanged()
    {
        if (_suppressFilterRefresh)
        {
            return;
        }

        _ = RefreshAsync();
    }

    private async Task LoadMetaAsync(IBoardGateway gateway, CancellationToken cancellationToken)
    {
        if (_metaLoaded)
        {
            return;
        }

        try
        {
            var meta = await gateway.GetMetaAsync(cancellationToken).ConfigureAwait(true);
            ApplyMeta(meta);
            _metaLoaded = true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is DaemonUnavailableException or RpcClientException)
        {
            // 花名册拉不到不影响看板：任务照常显示英文 id，下次刷新再试。
        }
    }

    private void ApplyMeta(BoardMetaDto meta)
    {
        _employees.Clear();
        foreach (var employee in meta.Employees ?? [])
        {
            _employees[employee.Id] = employee;
        }

        var employeeValue = SelectedEmployee?.Value;

        _suppressFilterRefresh = true;
        try
        {
            EmployeeOptions.Clear();
            EmployeeOptions.Add(new BoardFilterOption(null, "全部员工"));
            EmployeeOptions.Add(BoardFilterOption.Separator());
            foreach (var employee in meta.Employees ?? [])
            {
                var label = string.IsNullOrWhiteSpace(employee.Role)
                    ? employee.Name
                    : $"{employee.Name} · {employee.Role}";
                EmployeeOptions.Add(new BoardFilterOption(employee.Id, label));
            }

            SelectedEmployee = EmployeeOptions.FirstOrDefault(
                                   option => !option.IsSeparator
                                             && string.Equals(option.Value, employeeValue, StringComparison.Ordinal))
                               ?? EmployeeOptions[0];
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    private void ApplyList(IReadOnlyList<BoardTaskDto> tasks, int total)
    {
        AllTasks.Clear();
        foreach (var task in tasks)
        {
            AllTasks.Add(new BoardTaskItem(task, _employees));
        }

        Total = total;
        UpdateStatusCounts();
        RebuildProjectOptions();
        SortTasks();
    }

    private void UpdateStatusCounts()
    {
        StatusFilters[0].Count = AllTasks.Count;
        foreach (var filter in StatusFilters.Where(filter => !filter.IsSeparator && filter.Key is not null))
        {
            filter.Count = AllTasks.Count(
                item => string.Equals(item.StatusRaw, filter.Key, StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// 项目下拉从当前任务派生：Squad 的 <c>project</c> 是自由文本，meta.projects 只是注册表，
    /// 按注册表 id 过滤会漏掉大量写项目名的任务。Value 保留任务上的原始字符串，保证 exact match。
    /// </summary>
    private void RebuildProjectOptions()
    {
        // 已经按某个项目/未纳入项目过滤时，本次结果只包含该项目的任务；
        // 再从结果派生会把下拉缩成只剩这一项，用户就换不了项目了。保持原列表。
        if (SelectedProject is { } selected
            && (selected.Value is not null || selected.IsUnassigned))
        {
            return;
        }

        var currentValue = SelectedProject?.Value;
        var currentUnassigned = SelectedProject?.IsUnassigned == true;

        var projects = AllTasks
            .Select(task => task.Project)
            .Where(project => !string.IsNullOrWhiteSpace(project))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(project => project, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        var unassignedCount = AllTasks.Count(task => string.IsNullOrWhiteSpace(task.Project));

        _suppressFilterRefresh = true;
        try
        {
            ProjectOptions.Clear();
            ProjectOptions.Add(new BoardFilterOption(null, "全部项目", count: AllTasks.Count));
            ProjectOptions.Add(new BoardFilterOption(
                null,
                "未纳入项目",
                isUnassigned: true,
                count: unassignedCount));
            ProjectOptions.Add(BoardFilterOption.Separator());
            foreach (var project in projects)
            {
                ProjectOptions.Add(new BoardFilterOption(
                    project,
                    project,
                    count: AllTasks.Count(task => string.Equals(task.Project, project, StringComparison.Ordinal))));
            }

            SelectedProject = currentUnassigned
                ? ProjectOptions.First(option => option.IsUnassigned)
                : ProjectOptions.FirstOrDefault(
                      option => !option.IsSeparator
                                && !option.IsUnassigned
                                && string.Equals(option.Value, currentValue, StringComparison.Ordinal))
                  ?? ProjectOptions[0];
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    private void SortTasks()
    {
        var ordered = SortTasksCore().ToArray();
        AllTasks.Clear();
        foreach (var item in ordered)
        {
            AllTasks.Add(item);
        }

        ApplyClientFilters();
    }

    private IEnumerable<BoardTaskItem> SortTasksCore()
    {
        var descending = SortDescending;
        IEnumerable<BoardTaskItem> ordered = SelectedSortOption?.Key switch
        {
            "created" => descending
                ? AllTasks.OrderByDescending(item => item.CreatedAt ?? DateTimeOffset.MinValue)
                : AllTasks.OrderBy(item => item.CreatedAt ?? DateTimeOffset.MinValue),
            "due" => SortByDue(descending),
            "priority" => descending
                ? AllTasks.OrderBy(item => BoardText.PriorityRank(item.PriorityRaw))
                : AllTasks.OrderByDescending(item => BoardText.PriorityRank(item.PriorityRaw)),
            _ => descending
                ? AllTasks.OrderByDescending(item => item.UpdatedAt ?? item.CreatedAt ?? DateTimeOffset.MinValue)
                : AllTasks.OrderBy(item => item.UpdatedAt ?? item.CreatedAt ?? DateTimeOffset.MinValue),
        };

        return ordered;
    }

    /// <summary>截止时间排序：没有截止的永远排最后。</summary>
    private IEnumerable<BoardTaskItem> SortByDue(bool descending)
    {
        var withDue = AllTasks.Where(item => item.DueDate is not null);
        var withoutDue = AllTasks.Where(item => item.DueDate is null);

        var sorted = descending
            ? withDue.OrderByDescending(item => item.DueDate!.Value)
            : withDue.OrderBy(item => item.DueDate!.Value);

        return sorted.Concat(withoutDue);
    }

    private void ApplyClientFilters()
    {
        var statusKey = SelectedStatusFilter?.Key;
        var query = SearchText?.Trim() ?? "";
        var unassignedOnly = SelectedProject?.IsUnassigned == true;

        var filtered = AllTasks.Where(item =>
            (statusKey is null || string.Equals(item.StatusRaw, statusKey, StringComparison.Ordinal))
            && (!unassignedOnly || string.IsNullOrWhiteSpace(item.Project))
            && MatchesSearch(item, query));

        Tasks.Clear();
        foreach (var item in filtered)
        {
            Tasks.Add(item);
        }

        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static bool MatchesSearch(BoardTaskItem item, string query)
    {
        if (query.Length == 0)
        {
            return true;
        }

        if (item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Project.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return item.Tags.Any(tag => tag.Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    private void RestoreSelection(string? selectedId)
    {
        if (selectedId is null)
        {
            SelectedTask = null;
            SelectedDetail = null;
            return;
        }

        var again = Tasks.FirstOrDefault(
            item => string.Equals(item.Id, selectedId, StringComparison.Ordinal));

        if (again is null)
        {
            SelectedTask = null;
            SelectedDetail = null;
            return;
        }

        SelectedTask = again;
    }

    private async Task LoadDetailAsync(BoardTaskItem? task, CancellationToken cancellationToken = default)
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;

        if (task is null || _gateway is not { IsConnected: true } gateway)
        {
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _detailCts = cts;
        try
        {
            var detail = await gateway.GetTaskAsync(task.Id, cts.Token).ConfigureAwait(true);
            if (!string.Equals(SelectedTask?.Id, task.Id, StringComparison.Ordinal))
            {
                return;
            }

            SelectedDetail = new BoardTaskDetailItem(detail, _employees);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is DaemonUnavailableException or RpcClientException)
        {
            ErrorText = $"任务详情载入失败：{Describe(ex)}";
            OnPropertyChanged(nameof(HasError));
        }
        finally
        {
            if (ReferenceEquals(_detailCts, cts))
            {
                _detailCts = null;
            }

            cts.Dispose();
        }
    }

    private void CancelLoads()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;
    }

    private static string Describe(Exception ex) => ex switch
    {
        RpcClientException rpc => rpc.Message,
        _ => ex.Message,
    };
}
