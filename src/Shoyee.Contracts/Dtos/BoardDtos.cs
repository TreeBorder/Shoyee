namespace Shoyee.Contracts.Dtos;

/// <summary><c>board.get</c> 的请求。</summary>
/// <param name="Project">按项目过滤（可选）。</param>
/// <param name="Employee">按认领员工英文名过滤（可选）。</param>
/// <param name="LimitPerColumn">每列最多返回条数（1–50，默认 20）。</param>
public sealed record BoardGetRequest(
    string? Project = null,
    string? Employee = null,
    int LimitPerColumn = 20);

/// <summary>看板快照：按状态分列。</summary>
/// <param name="Project">当前项目过滤（null = 全部项目）。</param>
/// <param name="Employee">当前员工过滤（null = 全部员工）。</param>
/// <param name="Total">符合过滤条件的任务总数。</param>
/// <param name="Columns">固定顺序：Pending / InProgress / Failed / Completed / Cancelled。</param>
public sealed record BoardSnapshotDto(
    string? Project,
    string? Employee,
    int Total,
    IReadOnlyList<BoardColumnDto> Columns);

/// <summary>看板的一列。</summary>
/// <param name="Status">状态字符串（Pending / InProgress / Failed / Completed / Cancelled）。</param>
/// <param name="Count">该列真实总数（可能大于 <paramref name="Items"/> 的条数）。</param>
/// <param name="Items">该列的前 N 条任务。</param>
public sealed record BoardColumnDto(
    string Status,
    int Count,
    IReadOnlyList<BoardTaskDto> Items);

/// <summary>看板上的一个任务（卡片/详情共用；字段与 Squad 的 TaskRecord 对齐）。</summary>
/// <param name="Id">8 位短 id。</param>
/// <param name="Title">标题。</param>
/// <param name="Description">详细描述。</param>
/// <param name="Status">状态字符串。</param>
/// <param name="AssignedTo">认领员工英文名（未认领为 null）。</param>
/// <param name="CreatedAt">创建时间。</param>
/// <param name="UpdatedAt">最后更新时间。</param>
/// <param name="CompletedAt">完成时间。</param>
/// <param name="Project">所属项目（空串 = 未归入项目）。</param>
/// <param name="Source">来源。</param>
/// <param name="Date">创建日（按 UTC，<c>yyyy-MM-dd</c>）。</param>
/// <param name="ResultSummary">完成摘要。</param>
/// <param name="ErrorMessage">失败原因。</param>
/// <param name="ParentId">父任务 id（顶层为 null）。</param>
/// <param name="Tags">标签。</param>
/// <param name="Priority">优先级（Low / Normal / High / Urgent）。</param>
/// <param name="DueDate">截止时间。</param>
/// <param name="CancelReason">取消原因。</param>
public sealed record BoardTaskDto(
    string Id,
    string Title,
    string Description,
    string Status,
    string? AssignedTo,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? UpdatedAt,
    DateTimeOffset? CompletedAt,
    string Project,
    string Source,
    string Date,
    string? ResultSummary,
    string? ErrorMessage,
    string? ParentId,
    IReadOnlyList<string> Tags,
    string Priority,
    DateTimeOffset? DueDate,
    string? CancelReason);

/// <summary><c>board.task</c> 的请求。</summary>
/// <param name="TaskId">任务 id。</param>
public sealed record BoardTaskRequest(string TaskId);

/// <summary>单个任务详情：任务本体 + 直接子任务。</summary>
/// <param name="Task">任务本体。</param>
/// <param name="Children">直接子任务。</param>
public sealed record BoardTaskDetailDto(
    BoardTaskDto Task,
    IReadOnlyList<BoardTaskDto> Children);

/// <summary><c>board.tasks</c> 的请求：平铺任务列表（时间筛选 + 分页）。</summary>
/// <param name="Project">按项目过滤（任务上的 project 原文，精确匹配）。</param>
/// <param name="Employee">按认领员工英文名过滤。</param>
/// <param name="Date">Squad 日期范围：<c>yyyy-MM-dd</c> / <c>yyyy-MM</c> / <c>a,b</c> 闭区间 / <c>all</c>。</param>
/// <param name="Status">状态字符串（可选）。</param>
/// <param name="Limit">页大小（1–100，默认 100）。</param>
/// <param name="Offset">跳过条数。</param>
public sealed record BoardListRequest(
    string? Project = null,
    string? Employee = null,
    string? Date = null,
    string? Status = null,
    int Limit = 100,
    int Offset = 0);

/// <summary><c>board.tasks</c> 的返回。</summary>
/// <param name="Total">符合条件总数（Squad 分页里的 total）。</param>
/// <param name="Items">当前页任务（Squad 按创建时间倒序）。</param>
public sealed record BoardListResult(
    int Total,
    IReadOnlyList<BoardTaskDto> Items);

/// <summary><c>board.meta</c> 的返回：看板过滤与中文名映射用的员工/项目。</summary>
/// <param name="Employees">员工花名册。</param>
/// <param name="Projects">项目列表。</param>
public sealed record BoardMetaDto(
    IReadOnlyList<BoardEmployeeDto> Employees,
    IReadOnlyList<BoardProjectDto> Projects);

/// <summary>看板用的员工（<c>assignedTo</c> 存英文 id，展示用中文名）。</summary>
/// <param name="Id">英文名（任务上的 <c>assignedTo</c>）。</param>
/// <param name="Name">中文名。</param>
/// <param name="Role">岗位。</param>
/// <param name="Status">Idle / Busy。</param>
public sealed record BoardEmployeeDto(
    string Id,
    string Name,
    string Role,
    string Status);

/// <summary>看板用的项目（过滤下拉）。</summary>
/// <param name="Id">项目 id。</param>
/// <param name="Name">项目名。</param>
/// <param name="Status">Active / Paused / Archived。</param>
public sealed record BoardProjectDto(
    string Id,
    string Name,
    string Status);
