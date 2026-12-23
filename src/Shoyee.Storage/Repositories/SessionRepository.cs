using Microsoft.EntityFrameworkCore;
using Shoyee.Contracts.Domain;
using Shoyee.Storage.Abstractions;
using Shoyee.Storage.Entities.Ops;
using Shoyee.Storage.Entities.Session;

namespace Shoyee.Storage.Repositories;

/// <summary>工作会话仓库（纯 EF）。</summary>
public sealed class SessionRepository : ISessionRepository
{
    private readonly IDbContextFactory<ShoyeeDbContext> _contextFactory;

    /// <summary>创建仓库。</summary>
    public SessionRepository(IDbContextFactory<ShoyeeDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<SessionRecord?> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var row = await context.Sessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        return row is null ? null : ToRecord(row);
    }

    /// <inheritdoc />
    public async Task<SessionRecord?> FindActiveAsync(string laneId, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var lane = await context.Lanes.AsNoTracking()
            .Where(x => x.Id == laneId)
            .Select(x => x.ActiveSessionId)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrEmpty(lane))
        {
            var pointed = await context.Sessions.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == lane && !x.Archived, cancellationToken);
            if (pointed is not null)
            {
                return ToRecord(pointed);
            }
        }

        var fallback = await context.Sessions.AsNoTracking()
            .Where(x => x.LaneId == laneId && !x.Archived)
            .OrderByDescending(x => x.LastActiveAt)
            .FirstOrDefaultAsync(cancellationToken);
        return fallback is null ? null : ToRecord(fallback);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SessionRecord>> ListAsync(
        Mode? mode = null,
        string? laneId = null,
        bool includeArchived = false,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var query = context.Sessions.AsNoTracking();
        if (mode is { } value)
        {
            query = query.Where(x => x.Mode == value);
        }

        if (laneId is not null)
        {
            query = query.Where(x => x.LaneId == laneId);
        }

        if (!includeArchived)
        {
            query = query.Where(x => !x.Archived);
        }

        // 定时任务的执行会话不是对话：只在任务页/执行台账里看，不进会话列表
        query = query.Where(x => !context.CronJobs.Any(c => c.SessionId == x.Id));

        var rows = await query.OrderByDescending(x => x.LastActiveAt)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return rows.Select(ToRecord).ToList();
    }

    /// <summary>
    /// 游标分页：按 (LastActiveAt desc, Id desc) keyset，避免 offset 在活跃会话插入时漏条/重条。
    /// </summary>
    public async Task<IReadOnlyList<SessionRecord>> ListPageAsync(
        Mode? mode,
        string? laneId,
        bool includeArchived,
        DateTimeOffset? beforeLastActiveAt,
        string? beforeId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var query = context.Sessions.AsNoTracking();
        if (mode is { } value)
        {
            query = query.Where(x => x.Mode == value);
        }

        if (laneId is not null)
        {
            query = query.Where(x => x.LaneId == laneId);
        }

        if (!includeArchived)
        {
            query = query.Where(x => !x.Archived);
        }

        if (beforeLastActiveAt is { } at && beforeId is not null)
        {
            query = query.Where(x => x.LastActiveAt < at || (x.LastActiveAt == at && string.Compare(x.Id, beforeId) < 0));
        }

        // 定时任务的执行会话不是对话：只在任务页/执行台账里看，不进会话列表
        query = query.Where(x => !context.CronJobs.Any(c => c.SessionId == x.Id));

        var rows = await query
            .OrderByDescending(x => x.LastActiveAt)
            .ThenByDescending(x => x.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return rows.Select(ToRecord).ToList();
    }

    /// <inheritdoc />
    public async Task<SessionRecord> CreateAsync(SessionRecord session, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(session.Id);
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var row = new SessionEntity
        {
            Id = session.Id,
            Mode = session.Mode,
            Origin = session.Origin,
            LaneId = session.LaneId,
            SessionKey = session.SessionKey,
            Title = session.Title,
            ParentSessionId = session.ParentSessionId,
            CreatedAt = session.CreatedAt == default ? now : session.CreatedAt,
            LastActiveAt = session.LastActiveAt == default ? now : session.LastActiveAt,
            Archived = session.Archived,
            Pinned = session.Pinned,
            Favorite = session.Favorite,
        };
        context.Sessions.Add(row);
        await context.SaveChangesAsync(cancellationToken);
        return ToRecord(row);
    }

    /// <inheritdoc />
    public async Task RenameAsync(string sessionId, string title, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var row = await context.Sessions.FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (row is null)
        {
            return;
        }

        row.Title = title;
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task ArchiveAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var row = await context.Sessions.FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (row is null)
        {
            return;
        }

        row.Archived = true;
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetPinnedAsync(string sessionId, bool pinned, CancellationToken cancellationToken = default)
        => await SetFlagAsync(sessionId, static (row, value) => row.Pinned = value, pinned, cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async Task SetFavoriteAsync(string sessionId, bool favorite, CancellationToken cancellationToken = default)
        => await SetFlagAsync(sessionId, static (row, value) => row.Favorite = value, favorite, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>置顶/收藏共用的单标志写入（会话不存在时静默返回）。</summary>
    private async Task SetFlagAsync(
        string sessionId,
        Action<SessionEntity, bool> apply,
        bool value,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var row = await context.Sessions.FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (row is null)
        {
            return;
        }

        apply(row, value);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// 只清「跟着这条会话走」的数据：框架会话状态、指向它的 Lane 指针、绑到它的 cron 任务
    /// （含执行台账）与审批记录。消息投影与 FTS 由 <c>IMessageRepository.DeleteSessionAsync</c> 负责，
    /// 调用方（SessionCatalog）先删消息再删会话——跨仓储没有共同事务，先删消息更安全：
    /// 中途失败只留下「会话还在但没消息」，重删一次即可。
    /// </remarks>
    public async Task DeleteAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // 指针悬空会让渠道下次入站找不到会话
        var lanes = await context.Lanes
            .Where(x => x.ActiveSessionId == sessionId)
            .ToListAsync(cancellationToken);
        foreach (var lane in lanes)
        {
            lane.ActiveSessionId = null;
        }

        // 框架会话状态的 storage_key = sessionId，或 sessionId|分区后缀
        var states = await context.SessionStates
            .Where(x => x.StorageKey == sessionId || x.StorageKey.StartsWith(sessionId + "|"))
            .ToListAsync(cancellationToken);

        var jobs = await context.CronJobs
            .Where(x => x.SessionId == sessionId)
            .ToListAsync(cancellationToken);
        var jobIds = jobs.Select(static job => job.Id).ToList();
        List<CronExecutionEntity> executions = [];
        if (jobIds.Count > 0)
        {
            executions = await context.CronExecutions
                .Where(x => jobIds.Contains(x.JobId))
                .ToListAsync(cancellationToken);
        }

        var approvals = await context.Approvals
            .Where(x => x.SessionId == sessionId)
            .ToListAsync(cancellationToken);

        var row = await context.Sessions.FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (row is null && lanes.Count == 0 && states.Count == 0 && jobs.Count == 0 && approvals.Count == 0)
        {
            return;
        }

        context.SessionStates.RemoveRange(states);
        context.CronExecutions.RemoveRange(executions);
        context.CronJobs.RemoveRange(jobs);
        context.Approvals.RemoveRange(approvals);
        if (row is not null)
        {
            context.Sessions.Remove(row);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task TouchAsync(string sessionId, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var row = await context.Sessions.FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken);
        if (row is null)
        {
            return;
        }

        row.LastActiveAt = at;
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task SetActiveForLaneAsync(string laneId, string sessionId, CancellationToken cancellationToken = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var lane = await context.Lanes.FirstOrDefaultAsync(x => x.Id == laneId, cancellationToken);
        if (lane is null)
        {
            return;
        }

        lane.ActiveSessionId = sessionId;
        await context.SaveChangesAsync(cancellationToken);
    }

    private static SessionRecord ToRecord(SessionEntity row) => new(
        row.Id,
        row.Mode,
        row.Origin,
        row.LaneId,
        row.SessionKey,
        row.Title,
        row.ParentSessionId,
        row.CreatedAt,
        row.LastActiveAt,
        row.Archived,
        row.Pinned,
        row.Favorite);
}
