using Shoyee.Contracts.Abstractions;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Options;
using Shoyee.Contracts.Rpc;
using Shoyee.Storage.Abstractions;

namespace Shoyee.Handlers.Commands;

/// <summary>
/// <c>/status</c>：运行状态速览（模型 / 审批 / 会话与上下文 / 今日用量）。
///
/// 只读诊断，不是配置修改入口。工作模式看当前会话，角色模式看 Lane 时间线；
/// 上下文与用量都取模型的真实 usage（<see cref="IUsageRepository"/>），
/// 不做字符估算。每行带 emoji，和过程行的 🔧/✅/💭 前缀区分开。
/// </summary>
public sealed class StatusCommand : ICommandHandler
{
    private readonly WorkspaceConfig _config;
    private readonly ISessionService _sessions;
    private readonly IUsageRepository _usage;
    private readonly IApprovalConsole _approvals;

    /// <summary>创建指令。</summary>
    /// <param name="config">工作区配置（模型档位与详情）。</param>
    /// <param name="sessions">工作会话服务（当前会话规模）。</param>
    /// <param name="usage">用量仓库（上下文与今日累计）。</param>
    /// <param name="approvals">审批台（待处理项数）。</param>
    public StatusCommand(
        WorkspaceConfig config,
        ISessionService sessions,
        IUsageRepository usage,
        IApprovalConsole approvals)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(approvals);
        _config = config;
        _sessions = sessions;
        _usage = usage;
        _approvals = approvals;
    }

    /// <inheritdoc />
    public string CommandName => "status";

    /// <inheritdoc />
    public string Description => "运行状态";

    /// <inheritdoc />
    public async Task<string> HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.Now;
        var lines = new List<string>
        {
            $"🤖 模型：{_config.Models.Main.ModelId}",
            $"🐣 小模型：{_config.Models.Small.ModelId}",
        };

        var pending = _approvals.Peek(context.TargetId).Count;
        lines.Add(_approvals.IsAutoApprove(context.TargetId)
            ? "🔓 审批：免审批模式已开启（/autoapprove off 关闭）"
            : pending > 0
                ? $"🛡 审批：{pending} 项等你确认（/approve 或 /reject）"
                : "🛡 审批：没有待处理");

        if (context.Mode == Mode.Work)
        {
            await AppendWorkSessionAsync(lines, context.TargetId, now, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            lines.Add($"💬 对话：{TableText.Cell(context.LaneId)}（一条时间线，没有会话）");
        }

        // 角色模式的 EventSessionId 是 Lane id，工作模式是会话 id；两者都在 usage 表里
        var last = await _usage.GetLastCallAsync(context.TargetId, cancellationToken).ConfigureAwait(false);
        lines.Add(last is { InputTokens: > 0 }
            ? last is { CacheHitTokens: > 0 }
                ? $"🧠 上下文：{last.InputTokens:N0} token（命中 {last.CacheHitTokens:N0}，{last.CacheHitTokens * 100.0 / last.InputTokens:F0}%）"
                : $"🧠 上下文：{last.InputTokens:N0} token"
            : "🧠 上下文：还没有模型调用记录");

        var start = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, now.Offset);
        var totals = await _usage
            .GetTotalsAsync(start, now, context.TargetId, cancellationToken)
            .ConfigureAwait(false);
        lines.Add(totals.Calls > 0
            ? $"📈 今日：入 {totals.InputTokens:N0} / 出 {totals.OutputTokens:N0}（{totals.Calls} 次）"
            : "📈 今日：暂无用量");

        var fallback = _config.Models.Fallbacks is { Count: > 0 } chain
            ? $"｜备用 {chain.Count} 个"
            : string.Empty;
        lines.Add($"🔎 详情：主 {_config.Models.Main.BaseUrl}｜小 {_config.Models.Small.BaseUrl}{fallback}｜工作区 {_config.Root}");
        return string.Join('\n', lines);
    }

    private async Task AppendWorkSessionAsync(
        List<string> lines,
        string sessionId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        try
        {
            var detail = await _sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false);
            lines.Add($"💬 会话：{TableText.Cell(detail.Title ?? detail.Id)}（消息 {detail.MessageCount} 条）");
            lines.Add(
                $"🕐 创建：{detail.CreatedAt.ToLocalTime():MM-dd HH:mm} · 已开 {Elapsed(now - detail.CreatedAt)}"
                + $" · 最后 {detail.LastActiveAt.ToLocalTime():HH:mm}");
        }
        catch (RpcException)
        {
            // TargetId 回退到 Lane id 时说明还没建会话：这不是错误，只是还没聊
            lines.Add("💬 会话：还没建立（聊一句或 /new）");
        }
    }

    /// <summary>开场时长（天级用「N天N小时」，小时级用「N小时N分」，不足一小时用「N分」）。</summary>
    private static string Elapsed(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span.TotalDays >= 1)
        {
            return $"{(int)span.TotalDays}天{span.Hours}小时";
        }

        return span.TotalHours >= 1 ? $"{span.Hours}小时{span.Minutes}分" : $"{(int)span.TotalMinutes}分";
    }
}
