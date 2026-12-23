using System.Globalization;
using System.Net;
using System.Text.Json;
using Shoyee.Contracts.Abstractions;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Options;
using Shoyee.Contracts.Rpc;

namespace Shoyee.Squad;

/// <summary>
/// Squad REST 的看板数据面实现（api.md §4.2 / §4.3）：只读，不写任务。
///
/// 约定：
/// <list type="bullet">
/// <item>BaseAddress 取 <see cref="BoardOptions.ResolveUrl"/>，相对路径拼 <c>/api/...</c>；</item>
/// <item>配置了 API Key 时带 <c>Authorization: Bearer &lt;key&gt;</c>（Squad 同时支持 X-Api-Key）；</item>
/// <item>非 2xx 读响应体 <c>{"error":"..."}</c>，404（仅任务详情）映射为 <see cref="RpcErrors.NotFound"/>，其余映射为 <see cref="RpcErrors.Internal"/>；</item>
/// <item>网络异常、超时、JSON 解析失败同样映射为 <see cref="RpcErrors.Internal"/>。</item>
/// </list>
/// </summary>
public sealed class SquadBoardClient : IBoardService
{
    /// <summary>DI 中命名 HttpClient 的名字（见 <see cref="ServiceExtensions"/>）。</summary>
    public const string HttpClientName = "squad-board";

    private const int MaxErrorBodyLength = 300;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // Squad 的字段名是 camelCase；忽略未知字段（TaskRecord 字段比 BoardTaskDto 多）
        PropertyNameCaseInsensitive = true,
    };

    private readonly HttpClient _http;
    private readonly string? _apiKey;

    /// <summary>创建客户端。</summary>
    /// <param name="options">看板配置；必须已启用并填了 <c>url</c>。</param>
    /// <param name="httpClient">HTTP 客户端（测试可注入带假 handler 的实例）。</param>
    /// <exception cref="InvalidOperationException">看板未启用（缺 <c>url</c>）。</exception>
    public SquadBoardClient(BoardOptions options, HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);

        var baseUrl = options.ResolveUrl()
            ?? throw new InvalidOperationException("看板未启用：需要 board.enabled=true 且配置 board.url。");

        _http = httpClient;
        // 末尾斜杠保证相对路径按目录解析，不会把最后一段当文件替换掉
        _http.BaseAddress ??= new Uri(baseUrl.TrimEnd('/') + "/");
        _apiKey = options.ResolveApiKey();
    }

    /// <inheritdoc />
    public async Task<BoardSnapshotDto> GetBoardAsync(
        BoardGetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = await GetAsync(
                "api/tasks/board" + BuildBoardQuery(request),
                taskDetail: false,
                cancellationToken)
            .ConfigureAwait(false);

        SquadBoardResponse response;
        try
        {
            response = JsonSerializer.Deserialize<SquadBoardResponse>(body, JsonOptions)
                ?? throw new JsonException("响应体是 null。");
        }
        catch (JsonException ex)
        {
            throw new RpcException(
                RpcErrors.Internal,
                "Squad 看板接口返回了无法解析的 JSON：" + ex.Message);
        }

        var columns = response.Columns is null
            ? []
            : response.Columns.Select(MapColumn).ToArray();

        return new BoardSnapshotDto(
            response.Project,
            response.Employee,
            response.Total,
            columns);
    }

    /// <inheritdoc />
    public async Task<BoardTaskDetailDto> GetTaskAsync(
        string taskId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);

        var body = await GetAsync(
                "api/tasks/" + Uri.EscapeDataString(taskId),
                taskDetail: true,
                cancellationToken)
            .ConfigureAwait(false);

        SquadTaskDetailResponse response;
        try
        {
            response = JsonSerializer.Deserialize<SquadTaskDetailResponse>(body, JsonOptions)
                ?? throw new JsonException("响应体是 null。");
        }
        catch (JsonException ex)
        {
            throw new RpcException(
                RpcErrors.Internal,
                "Squad 任务接口返回了无法解析的 JSON：" + ex.Message);
        }

        if (response.Task is null)
        {
            throw new RpcException(RpcErrors.Internal, $"Squad 任务 {taskId} 的详情缺少 task 字段。");
        }

        var children = response.Children is null
            ? []
            : response.Children.Select(MapTask).ToArray();

        return new BoardTaskDetailDto(MapTask(response.Task), children);
    }

    /// <inheritdoc />
    public async Task<BoardMetaDto> GetMetaAsync(CancellationToken cancellationToken = default)
    {
        var employeesTask = GetAsync("api/employees", taskDetail: false, cancellationToken);
        var projectsTask = GetAsync("api/projects?limit=50", taskDetail: false, cancellationToken);
        await Task.WhenAll(employeesTask, projectsTask).ConfigureAwait(false);

        var employees = DeserializeMeta<SquadEmployeeListResponse>(
            await employeesTask.ConfigureAwait(false), "员工");
        var projects = DeserializeMeta<SquadProjectListResponse>(
            await projectsTask.ConfigureAwait(false), "项目");

        return new BoardMetaDto(
            employees.Items is null
                ? []
                : employees.Items
                    .Where(item => !string.IsNullOrWhiteSpace(item?.Id))
                    .Select(item => new BoardEmployeeDto(
                        item!.Id!,
                        string.IsNullOrWhiteSpace(item.Name) ? item.Id! : item.Name!,
                        item.Role ?? string.Empty,
                        item.Status ?? string.Empty))
                    .ToArray(),
            projects.Items is null
                ? []
                : projects.Items
                    .Where(item => !string.IsNullOrWhiteSpace(item?.Id))
                    .Select(item => new BoardProjectDto(
                        item!.Id!,
                        string.IsNullOrWhiteSpace(item.Name) ? item.Id! : item.Name!,
                        item.Status ?? string.Empty))
                    .ToArray());
    }

    /// <inheritdoc />
    public async Task<BoardListResult> GetTasksAsync(
        BoardListRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = await GetAsync(
                "api/tasks" + BuildTaskQuery(request),
                taskDetail: false,
                cancellationToken)
            .ConfigureAwait(false);

        var response = DeserializeMeta<SquadTaskListResponse>(body, "任务列表");
        return new BoardListResult(
            response.Total,
            response.Items is null ? [] : response.Items.Select(MapTask).ToArray());
    }

    /// <summary>GET 一个相对路径；非 2xx / 网络异常 / 超时都转成 <see cref="RpcException"/>。</summary>
    /// <param name="path">相对 BaseAddress 的路径（不含前导斜杠）。</param>
    /// <param name="taskDetail">true 时 404 映射为 NotFound（任务不存在），否则归为 Internal。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    private async Task<string> GetAsync(string path, bool taskDetail, CancellationToken cancellationToken)
    {
        var status = HttpStatusCode.OK;
        var body = string.Empty;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (!string.IsNullOrWhiteSpace(_apiKey))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);
            }

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                .ConfigureAwait(false);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                return body;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RpcException(RpcErrors.Internal, "Squad 看板请求超时。");
        }
        catch (HttpRequestException ex)
        {
            throw new RpcException(RpcErrors.Internal, "无法连接 Squad 看板服务：" + ex.Message);
        }

        var detail = ReadError(body);
        if (taskDetail && status == HttpStatusCode.NotFound)
        {
            throw new RpcException(RpcErrors.NotFound, detail ?? "任务不存在");
        }

        throw new RpcException(
            RpcErrors.Internal,
            detail is null
                ? $"Squad 看板接口返回 HTTP {(int)status}。"
                : $"Squad 看板接口返回 HTTP {(int)status}：{detail}");
    }

    /// <summary>读错误响应体：优先取 <c>{"error":"..."}</c>，不是 JSON 就回退到截断的原文。</summary>
    /// <param name="body">响应体。</param>
    private static string? ReadError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SquadErrorResponse>(body, JsonOptions);
            if (!string.IsNullOrWhiteSpace(parsed?.Error))
            {
                return parsed.Error;
            }
        }
        catch (JsonException)
        {
            // 不是错误对象（例如网关的 HTML 错误页）：按原文处理
        }

        var trimmed = body.Trim();
        return trimmed.Length <= MaxErrorBodyLength
            ? trimmed
            : trimmed[..MaxErrorBodyLength] + "…（已截断）";
    }

    /// <summary>拼看板查询串：只带非空过滤条件，<c>limitPerColumn</c> 总带（Squad 范围 1–50）。</summary>
    /// <param name="request">看板请求。</param>
    private static string BuildBoardQuery(BoardGetRequest request)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(request.Project))
        {
            parts.Add("project=" + Uri.EscapeDataString(request.Project));
        }

        if (!string.IsNullOrWhiteSpace(request.Employee))
        {
            parts.Add("employee=" + Uri.EscapeDataString(request.Employee));
        }

        var limit = Math.Clamp(request.LimitPerColumn, 1, 50);
        parts.Add("limitPerColumn=" + limit.ToString(CultureInfo.InvariantCulture));

        return "?" + string.Join("&", parts);
    }

    /// <summary>拼任务列表查询串：空条件不传，limit 夹到 1–100。</summary>
    /// <param name="request">列表请求。</param>
    private static string BuildTaskQuery(BoardListRequest request)
    {
        var parts = new List<string>(6);
        if (!string.IsNullOrWhiteSpace(request.Project))
        {
            parts.Add("project=" + Uri.EscapeDataString(request.Project));
        }

        if (!string.IsNullOrWhiteSpace(request.Employee))
        {
            parts.Add("employee=" + Uri.EscapeDataString(request.Employee));
        }

        if (!string.IsNullOrWhiteSpace(request.Date))
        {
            parts.Add("date=" + Uri.EscapeDataString(request.Date));
        }

        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            parts.Add("status=" + Uri.EscapeDataString(request.Status));
        }

        var limit = Math.Clamp(request.Limit, 1, 100);
        parts.Add("limit=" + limit.ToString(CultureInfo.InvariantCulture));
        parts.Add("offset=" + Math.Max(0, request.Offset).ToString(CultureInfo.InvariantCulture));

        return "?" + string.Join("&", parts);
    }

    private static BoardColumnDto MapColumn(SquadBoardColumn column)
        => new(
            column.Status ?? string.Empty,
            column.Count,
            column.Items is null ? [] : column.Items.Select(MapTask).ToArray());

    private static BoardTaskDto MapTask(SquadTaskRecord task)
        => new(
            Id: task.Id ?? string.Empty,
            Title: task.Title ?? string.Empty,
            Description: task.Description ?? string.Empty,
            Status: task.Status ?? string.Empty,
            AssignedTo: NullIfEmpty(task.AssignedTo),
            CreatedAt: ParseTimestamp(task.CreatedAt),
            UpdatedAt: ParseTimestamp(task.UpdatedAt),
            CompletedAt: ParseTimestamp(task.CompletedAt),
            Project: task.Project ?? string.Empty,
            Source: task.Source ?? string.Empty,
            Date: task.Date ?? string.Empty,
            ResultSummary: task.ResultSummary,
            ErrorMessage: task.ErrorMessage,
            ParentId: NullIfEmpty(task.ParentId),
            Tags: task.Tags is null ? [] : task.Tags.Where(tag => tag is not null).ToArray(),
            Priority: string.IsNullOrWhiteSpace(task.Priority) ? "Normal" : task.Priority,
            DueDate: ParseTimestamp(task.DueDate),
            CancelReason: task.CancelReason);

    /// <summary>反序列化元数据响应；解析失败统一转成 RpcException。</summary>
    /// <typeparam name="T">响应模型。</typeparam>
    /// <param name="body">响应体。</param>
    /// <param name="what">用于错误文案的中文名。</param>
    private static T DeserializeMeta<T>(string body, string what)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions)
                ?? throw new JsonException("响应体是 null。");
        }
        catch (JsonException ex)
        {
            throw new RpcException(
                RpcErrors.Internal,
                $"Squad {what}接口返回了无法解析的 JSON：" + ex.Message);
        }
    }

    /// <summary>解析时间：Squad 是 UTC ISO 8601，<c>dueDate</c> 可能不带时区后缀，按 UTC 解释。</summary>
    /// <param name="value">原始字符串。</param>
    private static DateTimeOffset? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed)
            ? parsed
            : null;
    }

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value;
}
