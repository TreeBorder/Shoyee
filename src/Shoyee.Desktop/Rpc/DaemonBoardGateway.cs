using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Rpc;

namespace Shoyee.Desktop.Rpc;

/// <summary>用工作连接实现任务看板的 RPC 面。</summary>
public sealed class DaemonBoardGateway : IBoardGateway
{
    private readonly DaemonConnection _connection;

    /// <summary>创建网关。</summary>
    /// <param name="connection">daemon 连接。</param>
    public DaemonBoardGateway(DaemonConnection connection) => _connection = connection;

    /// <inheritdoc />
    public bool IsConnected => _connection.IsConnected;

    /// <inheritdoc />
    public Task<BoardMetaDto> GetMetaAsync(CancellationToken cancellationToken = default)
        => _connection.CallWorkAsync<BoardMetaDto>(
            RpcMethods.BoardMeta,
            null,
            cancellationToken);

    /// <inheritdoc />
    public Task<BoardListResult> GetTasksAsync(
        BoardListRequest request,
        CancellationToken cancellationToken = default)
        => _connection.CallWorkAsync<BoardListResult>(
            RpcMethods.BoardTasks,
            request,
            cancellationToken);

    /// <inheritdoc />
    public Task<BoardTaskDetailDto> GetTaskAsync(
        string taskId,
        CancellationToken cancellationToken = default)
        => _connection.CallWorkAsync<BoardTaskDetailDto>(
            RpcMethods.BoardTask,
            new BoardTaskRequest(taskId),
            cancellationToken);
}
