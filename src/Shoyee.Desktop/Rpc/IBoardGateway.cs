using Shoyee.Contracts.Dtos;

namespace Shoyee.Desktop.Rpc;

/// <summary>
/// 任务看板页需要的 RPC 面（工作角色）。看板只读：拉任务列表与单个任务详情，
/// 任务的创建 / 流转仍由 Squad 侧完成。
/// </summary>
public interface IBoardGateway
{
    /// <summary>工作连接是否可用。</summary>
    bool IsConnected { get; }

    /// <summary>员工 / 项目花名册（员工中文名映射）。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardMetaDto> GetMetaAsync(CancellationToken cancellationToken = default);

    /// <summary>平铺任务列表（时间筛选 + 分页）。</summary>
    /// <param name="request">项目 / 员工 / 日期过滤与分页。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardListResult> GetTasksAsync(
        BoardListRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>单个任务详情（含直接子任务）。</summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardTaskDetailDto> GetTaskAsync(
        string taskId,
        CancellationToken cancellationToken = default);
}
