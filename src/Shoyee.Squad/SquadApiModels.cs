namespace Shoyee.Squad;

/// <summary>
/// Squad 看板响应（<c>GET /api/tasks/board</c>）的原始结构。
/// 只声明用得到的字段：反序列化时忽略未知字段，缺失字段保持默认值。
/// </summary>
internal sealed class SquadBoardResponse
{
    public string? Project { get; set; }

    public string? Employee { get; set; }

    public int Total { get; set; }

    public List<SquadBoardColumn>? Columns { get; set; }
}

/// <summary>Squad 看板的一列。</summary>
internal sealed class SquadBoardColumn
{
    public string? Status { get; set; }

    public int Count { get; set; }

    public List<SquadTaskRecord>? Items { get; set; }
}

/// <summary>Squad 任务列表响应（<c>GET /api/tasks</c>，api.md §2.5）。</summary>
internal sealed class SquadTaskListResponse
{
    public int Total { get; set; }

    public List<SquadTaskRecord>? Items { get; set; }
}

/// <summary>Squad 员工列表响应（<c>GET /api/employees</c>）。</summary>
internal sealed class SquadEmployeeListResponse
{
    public List<SquadEmployee>? Items { get; set; }
}

/// <summary>Squad 的员工（api.md §2.2）。</summary>
internal sealed class SquadEmployee
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Role { get; set; }

    public string? Status { get; set; }
}

/// <summary>Squad 项目列表响应（<c>GET /api/projects</c>）。</summary>
internal sealed class SquadProjectListResponse
{
    public List<SquadProject>? Items { get; set; }
}

/// <summary>Squad 的项目（api.md §2.4）。</summary>
internal sealed class SquadProject
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Status { get; set; }
}

/// <summary>Squad 任务详情响应（<c>GET /api/tasks/{id}</c>）。</summary>
internal sealed class SquadTaskDetailResponse
{
    public SquadTaskRecord? Task { get; set; }

    public List<SquadTaskRecord>? Children { get; set; }
}

/// <summary>Squad 的错误响应体：失败时统一是 <c>{"error":"..."}</c>。</summary>
internal sealed class SquadErrorResponse
{
    public string? Error { get; set; }
}

/// <summary>
/// Squad 的 TaskRecord（api.md §2.1）。时间字段保留原始字符串，
/// 由 <see cref="SquadBoardClient"/> 统一按 UTC 解析（<c>dueDate</c> 可能不带时区后缀）。
/// </summary>
internal sealed class SquadTaskRecord
{
    public string? Id { get; set; }

    public string? Title { get; set; }

    public string? Description { get; set; }

    public string? Status { get; set; }

    public string? AssignedTo { get; set; }

    public string? CreatedAt { get; set; }

    public string? UpdatedAt { get; set; }

    public string? CompletedAt { get; set; }

    public string? Project { get; set; }

    public string? Source { get; set; }

    public string? Date { get; set; }

    public string? ResultSummary { get; set; }

    public string? ErrorMessage { get; set; }

    public string? ParentId { get; set; }

    public List<string>? Tags { get; set; }

    public string? Priority { get; set; }

    public string? DueDate { get; set; }

    public string? CancelReason { get; set; }
}
