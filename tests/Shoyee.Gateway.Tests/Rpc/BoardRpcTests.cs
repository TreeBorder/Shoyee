using Xunit;
using Shoyee.Client.Rpc;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Rpc;
using Shoyee.Gateway.Tests.TestSupport;

namespace Shoyee.Gateway.Tests.Rpc;

public sealed class BoardRpcTests
{
    [Fact]
    public async Task BoardGet_ReturnsSnapshotFromService()
    {
        var board = new FakeBoardService();
        await using var bed = await GatewayTestBed.StartAsync(board: board);
        await using var client = await bed.ConnectAsync(ClientRole.DesktopWork);

        var snapshot = await client.CallAsync<BoardSnapshotDto>(
            RpcMethods.BoardGet,
            new BoardGetRequest("demo", "yueyue", 10));

        Assert.Equal(1, snapshot.Total);
        Assert.Equal("Pending", Assert.Single(snapshot.Columns).Status);
        var request = Assert.Single(board.Requests);
        Assert.Equal("demo", request.Project);
        Assert.Equal("yueyue", request.Employee);
        Assert.Equal(10, request.LimitPerColumn);
    }

    [Fact]
    public async Task BoardTask_ReturnsDetail()
    {
        var board = new FakeBoardService();
        await using var bed = await GatewayTestBed.StartAsync(board: board);
        await using var client = await bed.ConnectAsync(ClientRole.DesktopWork);

        var detail = await client.CallAsync<BoardTaskDetailDto>(
            RpcMethods.BoardTask,
            new BoardTaskRequest("t1"));

        Assert.Equal("t1", detail.Task.Id);
    }

    [Fact]
    public async Task BoardMeta_ReturnsEmployeeNames()
    {
        var board = new FakeBoardService();
        await using var bed = await GatewayTestBed.StartAsync(board: board);
        await using var client = await bed.ConnectAsync(ClientRole.DesktopWork);

        var meta = await client.CallAsync<BoardMetaDto>(RpcMethods.BoardMeta);

        Assert.Equal("苏玥", Assert.Single(meta.Employees).Name);
        Assert.Equal("示例项目", Assert.Single(meta.Projects).Name);
    }

    [Fact]
    public async Task BoardTasks_PassesDateAndPaging()
    {
        var board = new FakeBoardService();
        await using var bed = await GatewayTestBed.StartAsync(board: board);
        await using var client = await bed.ConnectAsync(ClientRole.DesktopWork);

        var result = await client.CallAsync<BoardListResult>(
            RpcMethods.BoardTasks,
            new BoardListRequest(Date: "2026-11-01,2026-11-18", Limit: 50, Offset: 0));

        Assert.Equal(1, result.Total);
        var request = Assert.Single(board.TaskRequests);
        Assert.Equal("2026-11-01,2026-11-18", request.Date);
        Assert.Equal(50, request.Limit);
    }

    [Fact]
    public async Task BoardGet_WithoutService_ReturnsInternal()
    {
        await using var bed = await GatewayTestBed.StartAsync();
        await using var client = await bed.ConnectAsync(ClientRole.DesktopWork);

        var error = await Assert.ThrowsAsync<RpcClientException>(
            () => client.CallAsync<BoardSnapshotDto>(RpcMethods.BoardGet, new BoardGetRequest()));

        Assert.Equal(RpcErrors.Internal, error.Code);
        Assert.Contains("board", error.Message);
    }

    [Fact]
    public async Task BoardGet_RoleplayDesktop_IsUnauthorized()
    {
        var board = new FakeBoardService();
        await using var bed = await GatewayTestBed.StartAsync(board: board);
        await using var client = await bed.ConnectAsync(
            ClientRole.DesktopRoleplay,
            Shoyee.Contracts.Options.LaneIds.DesktopRoleplay);

        var error = await Assert.ThrowsAsync<RpcClientException>(
            () => client.CallAsync<BoardSnapshotDto>(RpcMethods.BoardGet, new BoardGetRequest()));

        Assert.Equal(RpcErrors.UnauthorizedRole, error.Code);
    }
}
