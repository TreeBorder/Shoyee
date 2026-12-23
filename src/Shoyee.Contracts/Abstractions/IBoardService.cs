using Shoyee.Contracts.Dtos;

namespace Shoyee.Contracts.Abstractions;

/// <summary>
/// 任务看板的数据面（<c>board.get</c> / <c>board.task</c>）。
/// 只有工作区配置了 <c>board</c> 时才注册实现；没有实现时网关返回「未启用」。
/// </summary>
public interface IBoardService
{
    /// <summary>取看板快照。</summary>
    /// <param name="request">过滤条件与每列条数。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardSnapshotDto> GetBoardAsync(
        BoardGetRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>取单个任务详情（含直接子任务）。</summary>
    /// <param name="taskId">任务 id。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardTaskDetailDto> GetTaskAsync(
        string taskId,
        CancellationToken cancellationToken = default);

    /// <summary>取看板过滤与中文名映射用的员工/项目。</summary>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardMetaDto> GetMetaAsync(CancellationToken cancellationToken = default);

    /// <summary>平铺任务列表（时间筛选 + 分页）。</summary>
    /// <param name="request">过滤条件与分页。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<BoardListResult> GetTasksAsync(
        BoardListRequest request,
        CancellationToken cancellationToken = default);
}
