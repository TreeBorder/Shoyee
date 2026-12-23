using Shoyee.Client.Rpc;
using Shoyee.Contracts.Dtos;
using Shoyee.Desktop.Rpc;
using Shoyee.Desktop.ViewModels.Board;
using Xunit;

namespace Shoyee.Desktop.Tests;

/// <summary>任务看板：请求参数、时间筛选、排序、中文名、客户端过滤、详情与错误提示（用假网关）。</summary>
public sealed class BoardViewModelTests
{
    [Fact]
    public void DefaultRequestUsesLast30DaysAndSortsByCreatedDescending()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            3,
            [
                MakeTask("tOld", "旧任务", "Pending",
                    createdAt: DateTimeOffset.Now.AddHours(-3), updatedAt: DateTimeOffset.Now.AddHours(-3)),
                MakeTask("tNew", "新任务", "Completed",
                    createdAt: DateTimeOffset.Now.AddHours(-1), updatedAt: DateTimeOffset.Now.AddHours(-1)),
                MakeTask("tMid", "中间任务", "Failed",
                    createdAt: DateTimeOffset.Now.AddHours(-2), updatedAt: DateTimeOffset.Now.AddHours(-2)),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        var request = Assert.Single(gateway.Requests);
        Assert.Equal(ExpectedRange(30), request.Date);
        Assert.Equal(100, request.Limit);
        Assert.Equal(0, request.Offset);
        Assert.Null(request.Project);
        Assert.Null(request.Employee);

        Assert.Equal(
            ["tNew", "tMid", "tOld"],
            viewModel.Tasks.Select(task => task.Id).ToArray());
        Assert.Equal("创建时间", viewModel.SelectedSortOption!.Label);
        Assert.True(viewModel.SortDescending);
        Assert.Equal("降序 ↓", viewModel.SortDirectionLabel);
        Assert.Equal(3, viewModel.Total);
    }

    [Fact]
    public void TimeFilterChangesBoardTasksDate()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(0, []);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        viewModel.SelectedTimeFilter = viewModel.TimeFilters.First(filter => filter.Key == "today");
        Assert.Equal(ExpectedRange(1), gateway.Requests[^1].Date);

        viewModel.SelectedTimeFilter = viewModel.TimeFilters.First(filter => filter.Key == "7d");
        Assert.Equal(ExpectedRange(7), gateway.Requests[^1].Date);

        viewModel.SelectedTimeFilter = viewModel.TimeFilters.First(filter => filter.Key == "all");
        Assert.Equal("all", gateway.Requests[^1].Date);
    }

    [Fact]
    public void SortOptionsAndDirectionApplyClientSide()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            3,
            [
                MakeTask("a", "低优", "Pending", priority: "Low",
                    createdAt: DateTimeOffset.Now.AddHours(-1),
                    updatedAt: DateTimeOffset.Now.AddHours(-1)),
                MakeTask("b", "紧急", "Pending", priority: "Urgent",
                    createdAt: DateTimeOffset.Now.AddHours(-3),
                    updatedAt: DateTimeOffset.Now.AddHours(-2),
                    due: DateTimeOffset.Now.AddHours(2)),
                MakeTask("c", "高优", "Pending", priority: "High",
                    createdAt: DateTimeOffset.Now.AddHours(-2),
                    updatedAt: DateTimeOffset.Now.AddHours(-3),
                    due: DateTimeOffset.Now.AddHours(1)),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        viewModel.SelectedSortOption = viewModel.SortOptions.First(option => option.Key == "created");
        Assert.Equal(["a", "c", "b"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.ToggleSortDirectionCommand.Execute(null);
        Assert.False(viewModel.SortDescending);
        Assert.Equal("升序 ↑", viewModel.SortDirectionLabel);
        Assert.Equal(["b", "c", "a"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SelectedSortOption = viewModel.SortOptions.First(option => option.Key == "due");
        viewModel.SortDescending = false;
        Assert.Equal(["c", "b", "a"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SelectedSortOption = viewModel.SortOptions.First(option => option.Key == "priority");
        viewModel.SortDescending = true;
        Assert.Equal(["b", "c", "a"], viewModel.Tasks.Select(task => task.Id).ToArray());

        Assert.Single(gateway.Requests);
    }

    [Fact]
    public void PaginatesThroughAllPagesInOffsetOrder()
    {
        var tasks = Enumerable.Range(1, 250)
            .Select(index => MakeTask($"t{index}", $"任务{index}", "Pending"))
            .ToArray();
        var gateway = new FakeBoardGateway
        {
            Result = new BoardListResult(250, tasks),
        };

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal(250, viewModel.AllTasks.Count);
        Assert.Equal([0, 100, 200], gateway.Requests.Select(request => request.Offset).ToArray());
        Assert.False(viewModel.IsTruncated);
        Assert.Equal("共 250 个任务", viewModel.HeaderSubtitle);
    }

    [Fact]
    public void PaginationStopsWhenServerReturnsEmptyPage()
    {
        var tasks = Enumerable.Range(1, 100)
            .Select(index => MakeTask($"t{index}", $"任务{index}", "Pending"))
            .ToArray();
        var gateway = new FakeBoardGateway
        {
            // total 说 250，但服务端只有 100 条：不能死循环，也不谎报截断
            Result = new BoardListResult(250, tasks),
        };

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal(100, viewModel.AllTasks.Count);
        Assert.Equal([0, 100], gateway.Requests.Select(request => request.Offset).ToArray());
        Assert.False(viewModel.IsTruncated);
        Assert.Contains("共 250 个任务", viewModel.HeaderSubtitle, StringComparison.Ordinal);
        Assert.Contains("最多加载 2000 条", viewModel.TruncationText, StringComparison.Ordinal);
    }

    [Fact]
    public void ShowsTruncationHintWhenHittingCap()
    {
        var tasks = Enumerable.Range(1, 2500)
            .Select(index => MakeTask($"t{index}", $"任务{index}", "Pending"))
            .ToArray();
        var gateway = new FakeBoardGateway
        {
            Result = new BoardListResult(2500, tasks),
        };

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal(2000, viewModel.AllTasks.Count);
        Assert.Equal(20, gateway.Requests.Count);
        Assert.Equal(1900, gateway.Requests[^1].Offset);
        Assert.True(viewModel.IsTruncated);
        Assert.Contains("共 2500 条", viewModel.TruncationText, StringComparison.Ordinal);
        Assert.Contains("最多加载 2000 条", viewModel.TruncationText, StringComparison.Ordinal);
        Assert.Contains("已加载 2000 条", viewModel.HeaderSubtitle, StringComparison.Ordinal);
    }

    [Fact]
    public void CardTimeUsesUpdatedThenCreated()
    {
        var updated = new DateTimeOffset(2026, 11, 18, 9, 30, 0, TimeSpan.Zero);
        var created = new DateTimeOffset(2026, 11, 17, 8, 0, 0, TimeSpan.Zero);
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            2,
            [
                MakeTask("t1", "有更新时间", "Pending", createdAt: created, updatedAt: updated),
                MakeTask("t2", "只有创建时间", "Pending", createdAt: created) with { UpdatedAt = null },
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        var withUpdated = viewModel.Tasks.First(task => task.Id == "t1");
        var withoutUpdated = viewModel.Tasks.First(task => task.Id == "t2");
        Assert.Equal(updated.ToLocalTime().ToString("MM-dd HH:mm"), withUpdated.TimeText);
        Assert.Equal(created.ToLocalTime().ToString("MM-dd HH:mm"), withoutUpdated.TimeText);
    }

    [Fact]
    public void MetaMapsEmployeeIdsToChineseNamesForTasksAndChildren()
    {
        var gateway = new FakeBoardGateway
        {
            Meta = new BoardMetaDto(
                [
                    new BoardEmployeeDto("yueyue", "苏玥", "前端", "Idle"),
                    new BoardEmployeeDto("zhangtao", "张涛", "C#后端", "Busy"),
                ],
                [new BoardProjectDto("squad", "Squad", "Active")]),
        };
        var parent = MakeTask("t1", "补看板", "InProgress", assignedTo: "yueyue", priority: "High",
            project: "shoyee");
        gateway.Result = new BoardListResult(1, [parent]);
        gateway.Details["t1"] = new BoardTaskDetailDto(
            parent,
            [MakeTask("t1.1", "补表格", "Pending", assignedTo: "zhangtao", parentId: "t1")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal("苏玥", Assert.Single(viewModel.Tasks).AssignedToLabel);

        viewModel.SelectTaskCommand.Execute(viewModel.Tasks[0]);

        Assert.Equal("苏玥", viewModel.SelectedDetail!.Task.AssignedToLabel);
        var child = Assert.Single(viewModel.SelectedDetail.Children);
        Assert.Equal("张涛", child.AssignedToLabel);
        Assert.True(child.IsSubtask);
        Assert.True(viewModel.SelectedDetail.HasChildren);
    }

    [Fact]
    public void UnknownEmployeeIdFallsBackToEnglish()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            1,
            [MakeTask("t1", "补看板", "Pending", assignedTo: "someone")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal("someone", Assert.Single(viewModel.Tasks).AssignedToLabel);
    }

    [Fact]
    public void MetaFailureIsNotFatalAndKeepsEnglishIds()
    {
        var gateway = new FakeBoardGateway
        {
            MetaError = new RpcClientException(-32603, "花名册不可用"),
        };
        gateway.Result = new BoardListResult(
            1,
            [MakeTask("t1", "补看板", "Pending", assignedTo: "yueyue")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.False(viewModel.HasError);
        Assert.Equal("yueyue", Assert.Single(viewModel.Tasks).AssignedToLabel);
    }

    [Fact]
    public void StatusAndSearchFilterClientSideAndCountsUseLoadedPage()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            4,
            [
                MakeTask("p1", "补看板", "Pending", tags: ["桌面"],
                    createdAt: DateTimeOffset.Now.AddHours(-1), updatedAt: DateTimeOffset.Now.AddHours(-1)),
                MakeTask("p2", "写文档", "Pending", tags: ["文档"],
                    createdAt: DateTimeOffset.Now.AddHours(-2), updatedAt: DateTimeOffset.Now.AddHours(-2)),
                MakeTask("i1", "修登录", "InProgress", project: "secretary",
                    createdAt: DateTimeOffset.Now.AddHours(-3), updatedAt: DateTimeOffset.Now.AddHours(-3)),
                MakeTask("i2", "补看板详情", "InProgress", project: "shoyee",
                    createdAt: DateTimeOffset.Now.AddHours(-4), updatedAt: DateTimeOffset.Now.AddHours(-4)),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        // 数量按本次加载的 4 条统计
        Assert.Equal(4, viewModel.StatusFilters[0].Count);
        Assert.Equal(2, viewModel.StatusFilters.First(filter => filter.Key == "Pending").Count);

        viewModel.SelectedStatusFilter = viewModel.StatusFilters.First(filter => filter.Key == "Pending");
        Assert.Equal(["p1", "p2"], viewModel.Tasks.Select(task => task.Id).ToArray());
        Assert.Single(gateway.Requests);

        viewModel.SearchText = "看板";
        Assert.Equal(["p1"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SelectedStatusFilter = viewModel.StatusFilters[0];
        Assert.Equal(["p1", "i1", "i2"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SearchText = "p2";
        Assert.Equal(["p2"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SearchText = "文档";
        Assert.Equal(["p2"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SearchText = "secretary";
        Assert.Equal(["i1"], viewModel.Tasks.Select(task => task.Id).ToArray());

        viewModel.SearchText = "";
        Assert.Equal(4, viewModel.Tasks.Count);
    }

    [Fact]
    public async Task ProjectOptionsComeFromTasksAndFiltersAreSent()
    {
        var gateway = new FakeBoardGateway();
        gateway.Meta = new BoardMetaDto(
            [new BoardEmployeeDto("yueyue", "苏玥", "前端", "Idle")],
            [new BoardProjectDto("squad", "Squad", "Active")]);
        gateway.Result = new BoardListResult(
            3,
            [
                MakeTask("t1", "任务一", "Pending", project: "XcEms2"),
                MakeTask("t2", "任务二", "Pending", project: "Shoyee"),
                MakeTask("t3", "任务三", "Pending", project: "Playroom"),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Equal(
            ["全部项目", "未纳入项目", "Playroom", "Shoyee", "XcEms2"],
            viewModel.ProjectOptions
                .Where(option => !option.IsSeparator)
                .Select(option => option.Label)
                .ToArray());

        viewModel.SelectedProject = viewModel.ProjectOptions.First(option => option.Value == "Shoyee");
        Assert.Equal("Shoyee", gateway.Requests[^1].Project);

        viewModel.SelectedEmployee = viewModel.EmployeeOptions.First(option => option.Value == "yueyue");
        Assert.Equal("苏玥 · 前端", viewModel.SelectedEmployee.Label);
        Assert.Equal("yueyue", gateway.Requests[^1].Employee);
        Assert.Equal("Shoyee", gateway.Requests[^1].Project);

        await viewModel.RefreshAsync();
        Assert.Equal("Shoyee", viewModel.SelectedProject!.Value);
        Assert.Equal("yueyue", gateway.Requests[^1].Employee);
    }

    [Fact]
    public async Task ProjectSelectionAndOptionsArePreservedWhileFiltered()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            2,
            [
                MakeTask("t1", "任务一", "Pending", project: "Shoyee"),
                MakeTask("t2", "任务二", "Pending", project: "Playroom"),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);
        await viewModel.RefreshAsync();
        viewModel.SelectedProject = viewModel.ProjectOptions.First(option => option.Value == "Shoyee");
        Assert.Equal("Shoyee", viewModel.SelectedProject!.Value);

        // 服务端已按 Shoyee 过滤，刷新结果只剩 Shoyee；下拉仍要保留完整项目列表，不能缩成一项。
        gateway.Result = new BoardListResult(
            1,
            [MakeTask("t3", "任务三", "Pending", project: "Shoyee")]);
        await viewModel.RefreshAsync();

        Assert.Equal("Shoyee", viewModel.SelectedProject!.Value);
        Assert.Equal(
            ["全部项目", "未纳入项目", "Playroom", "Shoyee"],
            viewModel.ProjectOptions
                .Where(option => !option.IsSeparator)
                .Select(option => option.Label)
                .ToArray());
    }

    [Fact]
    public void DropdownsContainUnselectableSeparators()
    {
        var gateway = new FakeBoardGateway();
        gateway.Meta = new BoardMetaDto(
            [new BoardEmployeeDto("yueyue", "苏玥", "前端", "Idle")],
            []);
        gateway.Result = new BoardListResult(
            2,
            [
                MakeTask("t1", "有项目", "Pending", project: "Shoyee"),
                MakeTask("t2", "无项目", "Pending", project: ""),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.Contains(viewModel.StatusFilters, filter => filter.IsSeparator);
        Assert.Contains(viewModel.ProjectOptions, option => option.IsSeparator);
        Assert.Contains(viewModel.EmployeeOptions, option => option.IsSeparator);

        // 万一绑定把值设成分割线：回退到有效选项，不触发额外请求
        viewModel.SelectedStatusFilter = viewModel.StatusFilters.First(filter => filter.IsSeparator);
        Assert.False(viewModel.SelectedStatusFilter!.IsSeparator);
        Assert.Null(viewModel.SelectedStatusFilter.Key);

        var requestsAfterLoad = gateway.Requests.Count;
        viewModel.SelectedProject = viewModel.ProjectOptions.First(option => option.IsSeparator);
        Assert.False(viewModel.SelectedProject!.IsSeparator);
        Assert.Equal("全部项目", viewModel.SelectedProject.Label);

        viewModel.SelectedEmployee = viewModel.EmployeeOptions.First(option => option.IsSeparator);
        Assert.False(viewModel.SelectedEmployee!.IsSeparator);
        Assert.Equal("全部员工", viewModel.SelectedEmployee.Label);
        Assert.Equal(requestsAfterLoad, gateway.Requests.Count);
    }

    [Fact]
    public void UnassignedProjectFilterIsClientSideAndSendsNoProject()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(
            3,
            [
                MakeTask("t1", "无项目一", "Pending", project: "",
                    createdAt: DateTimeOffset.Now.AddHours(-1), updatedAt: DateTimeOffset.Now.AddHours(-1)),
                MakeTask("t2", "有项目", "Pending", project: "Shoyee",
                    createdAt: DateTimeOffset.Now.AddHours(-2), updatedAt: DateTimeOffset.Now.AddHours(-2)),
                MakeTask("t3", "无项目二", "Completed", project: "",
                    createdAt: DateTimeOffset.Now.AddHours(-3), updatedAt: DateTimeOffset.Now.AddHours(-3)),
            ]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        var unassigned = viewModel.ProjectOptions.Single(option => option.IsUnassigned);
        Assert.Equal("未纳入项目", unassigned.Label);
        Assert.Equal(2, unassigned.Count);
        Assert.Equal("未纳入项目 · 2", unassigned.DisplayLabel);
        Assert.Equal("全部项目 · 3", viewModel.ProjectOptions[0].DisplayLabel);
        Assert.Equal(1, viewModel.ProjectOptions.IndexOf(unassigned));

        viewModel.SelectedProject = unassigned;

        Assert.Null(gateway.Requests[^1].Project);
        Assert.True(viewModel.SelectedProject!.IsUnassigned);
        Assert.Equal(
            ["t1", "t3"],
            viewModel.Tasks.Select(task => task.Id).ToArray());
    }

    [Fact]
    public async Task ClearFiltersRestoresDefaults()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(1, [MakeTask("t1", "任务一", "Pending")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        viewModel.SelectedStatusFilter = viewModel.StatusFilters.First(filter => filter.Key == "Pending");
        viewModel.SearchText = "任务";
        viewModel.SelectedTimeFilter = viewModel.TimeFilters.First(filter => filter.Key == "all");
        viewModel.SelectedSortOption = viewModel.SortOptions.First(option => option.Key == "priority");
        viewModel.SortDescending = false;

        await viewModel.ClearFiltersCommand.ExecuteAsync(null);

        Assert.Null(viewModel.SelectedStatusFilter!.Key);
        Assert.Equal("", viewModel.SearchText);
        Assert.Equal("30d", viewModel.SelectedTimeFilter!.Key);
        Assert.Equal("created", viewModel.SelectedSortOption!.Key);
        Assert.True(viewModel.SortDescending);
        Assert.Equal(ExpectedRange(30), gateway.Requests[^1].Date);
    }

    [Fact]
    public void SelectingCardLoadsTaskDetail()
    {
        var gateway = new FakeBoardGateway();
        var parent = MakeTask("t1", "补看板", "InProgress", assignedTo: "zhangtao", priority: "High");
        gateway.Result = new BoardListResult(1, [parent]);
        gateway.Details["t1"] = new BoardTaskDetailDto(
            parent,
            [MakeTask("t1.1", "补表格", "Pending", parentId: "t1")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        var card = Assert.Single(viewModel.Tasks);
        Assert.False(viewModel.HasSelection);

        viewModel.SelectTaskCommand.Execute(card);

        Assert.True(viewModel.HasSelection);
        Assert.True(card.IsSelected);
        Assert.Equal("t1", viewModel.SelectedTask!.Id);
        Assert.NotNull(viewModel.SelectedDetail);
        Assert.Equal("t1", viewModel.SelectedDetail!.Task.Id);
        Assert.Equal("进行中", viewModel.SelectedDetail.Task.StatusLabel);
        Assert.Equal("高", viewModel.SelectedDetail.Task.PriorityLabel);
        Assert.Equal("zhangtao", viewModel.SelectedDetail.Task.AssignedToLabel);
        var child = Assert.Single(viewModel.SelectedDetail.Children);
        Assert.True(child.IsSubtask);
        Assert.True(viewModel.SelectedDetail.HasChildren);
    }

    [Fact]
    public void ShowsRpcErrorText()
    {
        var gateway = new FakeBoardGateway
        {
            Error = new RpcClientException(-32603, "daemon 没启用 board"),
        };

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.True(viewModel.HasError);
        Assert.Contains("看板载入失败", viewModel.ErrorText, StringComparison.Ordinal);
        Assert.Contains("daemon 没启用 board", viewModel.ErrorText, StringComparison.Ordinal);
        Assert.False(viewModel.IsLoading);
    }

    [Fact]
    public void EmptyResultIsEmpty()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(0, []);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        Assert.True(viewModel.IsEmpty);
        Assert.Empty(viewModel.Tasks);
        Assert.Equal(7, viewModel.StatusFilters.Count);
        Assert.All(
            viewModel.StatusFilters.Where(filter => !filter.IsSeparator),
            filter => Assert.Equal(0, filter.Count));
        Assert.False(viewModel.HasSelection);
        Assert.False(viewModel.HasError);
        Assert.False(viewModel.IsTruncated);
    }

    [Fact]
    public void NoMatchesAfterFilterIsEmpty()
    {
        var gateway = new FakeBoardGateway();
        gateway.Result = new BoardListResult(1, [MakeTask("t1", "补看板", "Pending")]);

        var viewModel = new BoardViewModel();
        viewModel.AttachGateway(gateway);

        viewModel.SearchText = "不存在";
        Assert.True(viewModel.IsEmpty);
        Assert.Equal(BoardText.EmptyListText, "没有符合条件的任务");
    }

    [Fact]
    public void CapabilityProbeNeedsConnectedState()
    {
        Assert.True(new DaemonConnectionState(DaemonStatus.Connected, Capabilities: ["board"]).HasCapability("board"));
        Assert.False(new DaemonConnectionState(DaemonStatus.Connected, Capabilities: ["cron"]).HasCapability("board"));
        Assert.False(new DaemonConnectionState(DaemonStatus.Connected).HasCapability("board"));
        Assert.False(new DaemonConnectionState(DaemonStatus.Disconnected, Capabilities: ["board"]).HasCapability("board"));
        Assert.False(new DaemonConnectionState(DaemonStatus.Connecting, Capabilities: ["board"]).HasCapability("board"));
    }

    private static string ExpectedRange(int days)
    {
        var today = DateTime.UtcNow.Date;
        var start = today.AddDays(-(days - 1));
        return $"{start:yyyy-MM-dd},{today:yyyy-MM-dd}";
    }

    private static BoardTaskDto MakeTask(
        string id,
        string title,
        string status,
        string? assignedTo = null,
        string priority = "Normal",
        string? summary = null,
        string? parentId = null,
        DateTimeOffset? due = null,
        string project = "shoyee",
        IReadOnlyList<string>? tags = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? updatedAt = null)
        => new(
            id,
            title,
            "任务描述",
            status,
            assignedTo,
            createdAt ?? DateTimeOffset.Now.AddDays(-1),
            updatedAt ?? DateTimeOffset.Now.AddHours(-1),
            status == "Completed" ? DateTimeOffset.Now.AddHours(-1) : null,
            project,
            "squad",
            "2026-11-18",
            summary,
            null,
            parentId,
            tags ?? ["看板"],
            priority,
            due,
            null);

    private sealed class FakeBoardGateway : IBoardGateway
    {
        public bool IsConnected { get; set; } = true;

        public BoardMetaDto Meta { get; set; } = new([], []);

        public Exception? MetaError { get; set; }

        public BoardListResult Result { get; set; } = new(0, []);

        public Dictionary<string, BoardTaskDetailDto> Details { get; } = [];

        public List<BoardListRequest> Requests { get; } = [];

        public Exception? Error { get; set; }

        public Task<BoardMetaDto> GetMetaAsync(CancellationToken cancellationToken = default)
        {
            if (MetaError is not null)
            {
                throw MetaError;
            }

            return Task.FromResult(Meta);
        }

        public Task<BoardListResult> GetTasksAsync(
            BoardListRequest request,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Error is not null)
            {
                throw Error;
            }

            var items = Result.Items
                .Skip(request.Offset)
                .Take(request.Limit)
                .ToArray();
            return Task.FromResult(new BoardListResult(Result.Total, items));
        }

        public Task<BoardTaskDetailDto> GetTaskAsync(
            string taskId,
            CancellationToken cancellationToken = default)
        {
            if (Details.TryGetValue(taskId, out var detail))
            {
                return Task.FromResult(detail);
            }

            var task = Result.Items.First(item => item.Id == taskId);
            return Task.FromResult(new BoardTaskDetailDto(task, []));
        }
    }
}
