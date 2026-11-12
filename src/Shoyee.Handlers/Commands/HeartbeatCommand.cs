using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Options;
using Shoyee.Proactive.Heartbeat;
using Shoyee.Storage.Abstractions;

namespace Shoyee.Handlers.Commands;

/// <summary>
/// <c>/heartbeat</c>：角色模式的心跳体检（启停、判定节奏、思念值、心跳更新时间、闲置时间、当前分区）。
///
/// 只读：用 <see cref="HeartbeatPolicy.ClassifyZone"/> 判分区，**不涨思念、不掷骰子**，
/// 和调度器真正跑一次心跳区分开。角色状态表里的原始值仍走 <c>/state</c>。
/// </summary>
public sealed class HeartbeatCommand : ICommandHandler
{
    private readonly WorkspaceConfig _config;
    private readonly IStateRepository _states;

    /// <summary>创建指令。</summary>
    /// <param name="config">工作区配置（心跳参数）。</param>
    /// <param name="states">状态仓库（思念值、用户最后一条消息时间）。</param>
    public HeartbeatCommand(
        WorkspaceConfig config,
        IStateRepository states)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(states);
        _config = config;
        _states = states;
    }

    /// <inheritdoc />
    public string CommandName => "heartbeat";

    /// <inheritdoc />
    public string Description => "心跳/思念";

    /// <inheritdoc />
    public async Task<string> HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
    {
        if (context.Mode != Mode.Roleplay)
        {
            return "🙅 心跳只在角色模式。";
        }

        var options = _config.Proactive.Heartbeat;
        if (!options.Enabled)
        {
            return "💤 心跳未启用。";
        }

        var now = DateTimeOffset.Now;
        var lastState = await _states.GetAsync(StateKeys.LastUserMessageAt, cancellationToken).ConfigureAwait(false);
        var last = HeartbeatService.TryParseTime(lastState?.Value, out var parsed) ? parsed : (DateTimeOffset?)null;
        var idle = last is { } at
            ? Math.Max(0, (int)(now - at).TotalMinutes)
            : int.MaxValue;
        var longing = await ReadLongingAsync(cancellationToken).ConfigureAwait(false);
        var zone = HeartbeatPolicy.ClassifyZone(TimeOnly.FromDateTime(now.DateTime), idle, options);

        var lines = new List<string>
        {
            "❤️ 心跳：启用",
            $"⏱ 判定：每 {options.MinMinutes}–{options.MaxMinutes} 分钟一次（不是每次都发）",
            $"💗 思念：{longing.Value}/{options.LongingCap}（触发线 {options.TriggerThreshold}，触发后 -{options.TriggerPenalty}）",
            longing.UpdatedAt is { } updated
                ? $"🔄 心跳更新：{updated.ToLocalTime():MM-dd HH:mm}（{Ago(now - updated)}）"
                : "🔄 心跳更新：还没有记录",
            last is { } interacted
                ? $"🕰 闲置：{idle} 分钟（最后互动 {interacted.ToLocalTime():MM-dd HH:mm}）"
                : "🕰 闲置：还没有任何互动记录",
            $"📍 分区：{ZoneName(zone)}（炽热 <{options.HotZoneMinutes} / 温存 <{options.CooldownMinutes} / 冷宫 ≥{options.CooldownMinutes}）",
            $"🌙 静默：{options.EffectiveQuietStart:HH\\:mm}–{options.EffectiveQuietEnd:HH\\:mm}",
        };
        return string.Join('\n', lines);
    }

    /// <summary>思念值 + 它最后一次被心跳写入的时间（<c>/state</c> 不管时间，这里给心跳体检用）。</summary>
    private async Task<(int Value, DateTimeOffset? UpdatedAt)> ReadLongingAsync(CancellationToken cancellationToken)
    {
        var state = await _states.GetAsync("longing", cancellationToken).ConfigureAwait(false);
        var value = int.TryParse(state?.Value, out var parsed) ? parsed : 0;
        return (value, state?.UpdatedAt);
    }

    private static string Ago(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
        {
            return "刚刚";
        }

        if (span < TimeSpan.FromHours(1))
        {
            return $"{(int)span.TotalMinutes} 分钟前";
        }

        return span < TimeSpan.FromDays(1)
            ? $"{(int)span.TotalHours} 小时前"
            : $"{(int)span.TotalDays} 天前";
    }

    private static string ZoneName(HeartbeatZone zone) => zone switch
    {
        HeartbeatZone.Disabled => "未启用",
        HeartbeatZone.QuietHours => "静默时段",
        HeartbeatZone.Hot => "炽热区",
        HeartbeatZone.Warm => "温存区",
        HeartbeatZone.Cold => "冷宫区",
        _ => zone.ToString(),
    };
}
