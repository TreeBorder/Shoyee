using CommunityToolkit.Mvvm.ComponentModel;
using Shoyee.Contracts.Dtos;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>看板上的一张任务卡片（来自 <c>board.get</c> / <c>board.task</c>）。</summary>
public partial class BoardTaskItem : ObservableObject
{
    private readonly IReadOnlyDictionary<string, BoardEmployeeDto>? _employees;

    /// <summary>从 RPC 的 <see cref="BoardTaskDto"/> 投影。</summary>
    /// <param name="task">任务本体。</param>
    /// <param name="employees">员工花名册（英文 id → 中文名）；null = 直接显示英文 id。</param>
    public BoardTaskItem(
        BoardTaskDto task,
        IReadOnlyDictionary<string, BoardEmployeeDto>? employees = null)
    {
        _employees = employees;
        Id = task.Id;
        Title = string.IsNullOrWhiteSpace(task.Title) ? "未命名任务" : task.Title;
        Description = task.Description;
        StatusRaw = task.Status;
        AssignedTo = task.AssignedTo;
        CreatedAt = task.CreatedAt;
        UpdatedAt = task.UpdatedAt;
        CompletedAt = task.CompletedAt;
        Project = task.Project;
        Source = task.Source;
        ResultSummary = task.ResultSummary;
        ErrorMessage = task.ErrorMessage;
        ParentId = task.ParentId;
        Tags = task.Tags ?? [];
        PriorityRaw = task.Priority;
        DueDate = task.DueDate;
        CancelReason = task.CancelReason;
    }

    /// <summary>任务 id。</summary>
    public string Id { get; }

    /// <summary>标题。</summary>
    public string Title { get; }

    /// <summary>详细描述。</summary>
    public string Description { get; }

    /// <summary>原始状态字符串。</summary>
    public string StatusRaw { get; }

    /// <summary>认领员工英文名（未认领为 null）。</summary>
    public string? AssignedTo { get; }

    /// <summary>创建时间。</summary>
    public DateTimeOffset? CreatedAt { get; }

    /// <summary>最后更新时间。</summary>
    public DateTimeOffset? UpdatedAt { get; }

    /// <summary>完成时间。</summary>
    public DateTimeOffset? CompletedAt { get; }

    /// <summary>所属项目（空串 = 未归入项目）。</summary>
    public string Project { get; }

    /// <summary>来源。</summary>
    public string Source { get; }

    /// <summary>完成摘要。</summary>
    public string? ResultSummary { get; }

    /// <summary>失败原因。</summary>
    public string? ErrorMessage { get; }

    /// <summary>父任务 id（顶层为 null）。</summary>
    public string? ParentId { get; }

    /// <summary>标签。</summary>
    public IReadOnlyList<string> Tags { get; }

    /// <summary>原始优先级（Low / Normal / High / Urgent）。</summary>
    public string PriorityRaw { get; }

    /// <summary>截止时间。</summary>
    public DateTimeOffset? DueDate { get; }

    /// <summary>取消原因。</summary>
    public string? CancelReason { get; }

    /// <summary>是否被看板详情面板选中（卡片高亮用）。</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>状态徽标文案。</summary>
    public string StatusLabel => BoardText.Status(StatusRaw);

    /// <summary>优先级的人话。</summary>
    public string PriorityLabel => BoardText.Priority(PriorityRaw);

    /// <summary>卡片上的优先级记号。</summary>
    public string PriorityMark => BoardText.PriorityMark(PriorityRaw);

    /// <summary>是否有优先级记号。</summary>
    public bool HasPriorityMark => PriorityMark.Length > 0;

    /// <summary>认领员工（未认领时的说明；认识 id 时显示中文名）。</summary>
    public string AssignedToLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(AssignedTo))
            {
                return "未认领";
            }

            return _employees is not null
                   && _employees.TryGetValue(AssignedTo, out var employee)
                   && !string.IsNullOrWhiteSpace(employee.Name)
                ? employee.Name
                : AssignedTo;
        }
    }

    /// <summary>项目（未归入时的说明）。</summary>
    public string ProjectLabel => string.IsNullOrWhiteSpace(Project) ? "未归入项目" : Project;

    /// <summary><c>parentId</c> 非空 = 子任务。接口不返回子任务进度，这里只做标记。</summary>
    public bool IsSubtask => !string.IsNullOrWhiteSpace(ParentId);

    /// <summary>子任务标记文案（顶层任务为空）。</summary>
    public string ProgressText => IsSubtask ? "子任务" : "";

    /// <summary>是否有标签。</summary>
    public bool HasTags => Tags.Count > 0;

    /// <summary>标签一行展示。</summary>
    public string TagsText => string.Join(" · ", Tags);

    /// <summary>是否有截止时间。</summary>
    public bool HasDue => DueDate is not null;

    /// <summary>截止时间（本地时间）。</summary>
    public string DueText => BoardText.Due(DueDate);

    /// <summary>
    /// 是否已逾期：接口不返回 overdue，桌面按本地时间判断；
    /// 已结束（完成 / 取消）的任务不再算逾期。
    /// </summary>
    public bool IsOverdue => DueDate is { } due
        && due < DateTimeOffset.Now
        && StatusRaw is not ("Completed" or "Cancelled");

    /// <summary>未逾期（给 XAML 里的取反绑定用）。</summary>
    public bool IsNotOverdue => !IsOverdue;

    /// <summary>创建时间。</summary>
    public string CreatedText => BoardText.Time(CreatedAt);

    /// <summary>最后更新时间。</summary>
    public string UpdatedText => BoardText.Time(UpdatedAt);

    /// <summary>完成时间。</summary>
    public string CompletedText => BoardText.Time(CompletedAt);

    /// <summary>列表卡片上的任务时间：更新时间优先，没有就创建时间。</summary>
    public string TimeText => BoardText.TaskTime(UpdatedAt ?? CreatedAt);

    /// <summary>是否有描述。</summary>
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    /// <summary>是否有完成摘要。</summary>
    public bool HasResultSummary => !string.IsNullOrWhiteSpace(ResultSummary);

    /// <summary>是否有失败原因。</summary>
    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(ErrorMessage);

    /// <summary>是否有取消原因。</summary>
    public bool HasCancelReason => !string.IsNullOrWhiteSpace(CancelReason);
}
