using System.Net;
using System.Text;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Options;
using Shoyee.Contracts.Rpc;
using Xunit;

namespace Shoyee.Squad.Tests;

/// <summary>
/// Squad 看板客户端：请求拼装、JSON 映射与错误处理。
/// 不连真网——HttpClient 由 <see cref="StubHandler"/> 假造。
/// </summary>
public sealed class SquadBoardClientTests
{
    private const string KeyEnv = "SHOYEE_TEST_SQUAD_KEY";

    [Fact]
    public async Task GetBoard_MapsColumnsAndItems()
    {
        var handler = new StubHandler(_ => Json(
            """
            {
              "project": null,
              "employee": null,
              "total": 9,
              "columns": [
                {
                  "status": "Pending",
                  "count": 3,
                  "items": [
                    {
                      "id": "aaaa0001",
                      "title": "做登录页",
                      "description": "对接认证 API",
                      "status": "Pending",
                      "assignedTo": null,
                      "createdAt": "2026-11-18T02:47:49.028Z",
                      "updatedAt": null,
                      "completedAt": null,
                      "project": "内部工具",
                      "source": "user",
                      "date": "2026-11-18",
                      "resultSummary": null,
                      "memberSessionId": null,
                      "errorMessage": null,
                      "parentId": null,
                      "tags": ["frontend", "login"],
                      "priority": "High",
                      "dueDate": "2026-12-01T00:00:00",
                      "cancelledAt": null,
                      "cancelledBy": null,
                      "cancelReason": null,
                      "payrollApplied": false
                    },
                    {
                      "id": "aaaa0002",
                      "title": "子任务",
                      "description": "",
                      "status": "Pending",
                      "assignedTo": "yueyue",
                      "createdAt": "2026-11-17T10:00:00Z",
                      "project": "",
                      "source": "",
                      "date": "2026-11-17",
                      "parentId": "aaaa0001",
                      "tags": [],
                      "priority": "Urgent",
                      "dueDate": null
                    }
                  ]
                },
                { "status": "InProgress", "count": 4, "items": [] },
                { "status": "Failed", "count": 1, "items": [] },
                { "status": "Completed", "count": 1, "items": [] },
                { "status": "Cancelled", "count": 0, "items": [] }
              ]
            }
            """));

        var board = await Client(handler).GetBoardAsync(new BoardGetRequest());

        Assert.Null(board.Project);
        Assert.Null(board.Employee);
        Assert.Equal(9, board.Total);
        Assert.Equal(
            ["Pending", "InProgress", "Failed", "Completed", "Cancelled"],
            board.Columns.Select(column => column.Status));
        Assert.Equal([3, 4, 1, 1, 0], board.Columns.Select(column => column.Count));
        Assert.Empty(board.Columns[1].Items);

        var first = board.Columns[0].Items[0];
        Assert.Equal("aaaa0001", first.Id);
        Assert.Equal("做登录页", first.Title);
        Assert.Equal("Pending", first.Status);
        Assert.Null(first.AssignedTo);
        Assert.Equal(DateTimeOffset.Parse("2026-11-18T02:47:49.028Z"), first.CreatedAt);
        Assert.Null(first.UpdatedAt);
        Assert.Null(first.CompletedAt);
        Assert.Equal("内部工具", first.Project);
        Assert.Equal("user", first.Source);
        Assert.Equal("2026-11-18", first.Date);
        Assert.Null(first.ParentId);
        Assert.Equal(["frontend", "login"], first.Tags);
        Assert.Equal("High", first.Priority);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), first.DueDate);

        var second = board.Columns[0].Items[1];
        Assert.Equal("yueyue", second.AssignedTo);
        Assert.Equal("aaaa0001", second.ParentId);
        Assert.Equal("Urgent", second.Priority);
        Assert.Null(second.DueDate);
        Assert.Empty(second.Tags);
        Assert.Equal(string.Empty, second.Project);
    }

    [Fact]
    public async Task GetBoard_OmitsEmptyFilters()
    {
        string? query = null;
        var handler = new StubHandler(request =>
        {
            query = request.RequestUri?.Query;
            return Json("""{"project":null,"employee":null,"total":0,"columns":[]}""");
        });

        await Client(handler).GetBoardAsync(new BoardGetRequest());

        Assert.Equal("?limitPerColumn=20", query);
    }

    [Fact]
    public async Task GetBoard_SendsOnlyProvidedFilters()
    {
        string? query = null;
        string? path = null;
        var handler = new StubHandler(request =>
        {
            path = request.RequestUri?.AbsolutePath;
            query = request.RequestUri?.Query;
            return Json("""{"project":"内部工具","employee":"yueyue","total":0,"columns":[]}""");
        });

        var board = await Client(handler).GetBoardAsync(
            new BoardGetRequest(Project: "内部工具", Employee: "yueyue", LimitPerColumn: 50));

        Assert.Equal("/api/tasks/board", path);
        Assert.NotNull(query);
        Assert.Contains("project=" + Uri.EscapeDataString("内部工具"), query);
        Assert.Contains("employee=yueyue", query);
        Assert.Contains("limitPerColumn=50", query);
        Assert.Equal("内部工具", board.Project);
        Assert.Equal("yueyue", board.Employee);
    }

    [Fact]
    public async Task Requests_SendBearerKeyWhenConfigured()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "squad-test-key");
        try
        {
            string? authorization = null;
            var handler = new StubHandler(request =>
            {
                authorization = request.Headers.Authorization?.ToString();
                return Json("""{"task":{"id":"aaaa0001","title":"x"},"children":[]}""");
            });

            await Client(handler, useApiKey: true).GetTaskAsync("aaaa0001");

            Assert.Equal("Bearer squad-test-key", authorization);
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
        }
    }

    [Fact]
    public async Task GetTask_MapsTaskAndChildren()
    {
        string? path = null;
        var handler = new StubHandler(request =>
        {
            path = request.RequestUri?.AbsolutePath;
            return Json(
                """
                {
                  "task": {
                    "id": "aaaa0001",
                    "title": "做登录页",
                    "description": "对接认证 API",
                    "status": "InProgress",
                    "assignedTo": "yueyue",
                    "project": "内部工具",
                    "priority": "High",
                    "parentId": null,
                    "tags": ["frontend"]
                  },
                  "children": [
                    { "id": "bbbb0001", "title": "写接口", "status": "Pending", "parentId": "aaaa0001", "priority": "Normal" },
                    { "id": "bbbb0002", "title": "写页面", "status": "Completed", "parentId": "aaaa0001", "priority": "Low", "completedAt": "2026-11-18T03:00:00Z" }
                  ]
                }
                """);
        });

        var detail = await Client(handler).GetTaskAsync("aaaa0001");

        Assert.Equal("/api/tasks/aaaa0001", path);
        Assert.Equal("aaaa0001", detail.Task.Id);
        Assert.Equal("yueyue", detail.Task.AssignedTo);
        Assert.Null(detail.Task.ParentId);
        Assert.Equal(2, detail.Children.Count);
        Assert.Equal(["写接口", "写页面"], detail.Children.Select(child => child.Title));
        Assert.All(detail.Children, child => Assert.Equal("aaaa0001", child.ParentId));
        Assert.Equal(DateTimeOffset.Parse("2026-11-18T03:00:00Z"), detail.Children[1].CompletedAt);
        Assert.Null(detail.Children[0].CompletedAt);
    }

    [Fact]
    public async Task GetTask_404_ThrowsNotFoundWithOriginalError()
    {
        var handler = new StubHandler(_ => Json(
            """{"error":"任务 'aaaa0001' 不存在"}""",
            HttpStatusCode.NotFound));

        var error = await Assert.ThrowsAsync<RpcException>(
            () => Client(handler).GetTaskAsync("aaaa0001"));

        Assert.Equal(RpcErrors.NotFound, error.Code);
        Assert.Contains("任务 'aaaa0001' 不存在", error.Message);
    }

    [Fact]
    public async Task GetTask_404WithoutBody_UsesDefaultMessage()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });

        var error = await Assert.ThrowsAsync<RpcException>(
            () => Client(handler).GetTaskAsync("aaaa0001"));

        Assert.Equal(RpcErrors.NotFound, error.Code);
        Assert.Contains("任务不存在", error.Message);
    }

    [Fact]
    public async Task GetBoard_400_ThrowsInternalWithOriginalError()
    {
        var handler = new StubHandler(_ => Json(
            """{"error":"limitPerColumn 超出范围"}""",
            HttpStatusCode.BadRequest));

        var error = await Assert.ThrowsAsync<RpcException>(
            () => Client(handler).GetBoardAsync(new BoardGetRequest()));

        Assert.Equal(RpcErrors.Internal, error.Code);
        Assert.Contains("limitPerColumn 超出范围", error.Message);
    }

    [Fact]
    public async Task NetworkFailure_WrappedAsInternal()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        var error = await Assert.ThrowsAsync<RpcException>(
            () => Client(handler).GetBoardAsync(new BoardGetRequest()));

        Assert.Equal(RpcErrors.Internal, error.Code);
        Assert.Contains("connection refused", error.Message);
    }

    [Fact]
    public async Task InvalidJson_WrappedAsInternal()
    {
        var handler = new StubHandler(_ => Json("<html>oops</html>"));

        var error = await Assert.ThrowsAsync<RpcException>(
            () => Client(handler).GetBoardAsync(new BoardGetRequest()));

        Assert.Equal(RpcErrors.Internal, error.Code);
    }

    [Fact]
    public async Task GetMeta_MapsEmployeeChineseNamesAndProjects()
    {
        var handler = new StubHandler(request =>
            request.RequestUri!.AbsolutePath.Contains("/api/employees")
                ? Json("""{"total":1,"items":[{"id":"yueyue","name":"苏玥","role":"前端","status":"Idle"}]}""")
                : Json("""{"total":1,"items":[{"id":"demo","name":"示例项目","status":"Active"}]}"""));

        var meta = await Client(handler).GetMetaAsync();

        var employee = Assert.Single(meta.Employees);
        Assert.Equal("yueyue", employee.Id);
        Assert.Equal("苏玥", employee.Name);
        Assert.Equal("示例项目", Assert.Single(meta.Projects).Name);
    }

    [Fact]
    public async Task GetTasks_PassesDateAndPagingAndMapsItems()
    {
        Uri? seen = null;
        var handler = new StubHandler(request =>
        {
            seen = request.RequestUri;
            return Json("""
                {"total":1,"limit":20,"offset":40,
                 "items":[{"id":"aaaa0001","title":"做登录页","status":"Pending",
                           "createdAt":"2026-11-18T02:47:49.028Z","project":"内部工具",
                           "priority":"High","tags":[]}]}
                """);
        });

        var result = await Client(handler).GetTasksAsync(
            new BoardListRequest(Date: "2026-11-01,2026-11-18", Status: "Pending", Limit: 20, Offset: 40));

        Assert.Equal(1, result.Total);
        Assert.Equal("做登录页", Assert.Single(result.Items).Title);
        Assert.NotNull(seen);
        Assert.Contains("date=2026-11-01%2C2026-11-18", seen!.Query);
        Assert.Contains("status=Pending", seen.Query);
        Assert.Contains("limit=20", seen.Query);
        Assert.Contains("offset=40", seen.Query);
    }

    private static SquadBoardClient Client(HttpMessageHandler handler, bool useApiKey = false)
        => new(
            new BoardOptions(true, "https://squad.test/", useApiKey ? KeyEnv : null),
            new HttpClient(handler));

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
