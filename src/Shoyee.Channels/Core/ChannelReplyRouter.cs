using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.Logging;
using Shoyee.Channels.Delivery;
using Shoyee.Contracts.Abstractions;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Rpc;
using Shoyee.Contracts.Text;
using Shoyee.Storage.Abstractions;

namespace Shoyee.Channels.Core;

/// <summary>
/// 回帖：把一轮的助手正文送回它来的那条 IM。
///
/// 去向**由轮次事件携带**（<c>turn.*.replyTarget</c>，入站时写进 <see cref="TurnSendRequest"/>）：
/// 主动消息（心跳/cron）的轮次没有地址，所以不会被误回帖；也不再按 Lane+会话 FIFO 猜对位
/// ——主动轮次插进来会把用户的去向挤错。
///
/// 这是事件**旁路**——它不负责转发给桌面（那是 Gateway 的 EventHub），
/// Daemon 把两者包成一个组合 sink。按轮末整条发，不逐 delta 发：
/// Mattermost/微信都是「一条消息一次送达」的体验，逐段刷会把长回答拆成碎片，
/// 微信还会把窗口配额打满。
///
/// 例外（**Mattermost 工作 Lane**）：在 <c>turn.tool</c> 边界先把已攒的正文发成独立一条——
/// 模型工具调用前说的中间正文不该和最后的答复粘成一条（桌面在同一位置收泡、工具后另起泡，
/// 这里与它对齐）。正文块**内部**仍不按段落拆，轮末只发没发过的尾部，发过的绝不重复。
/// </summary>
public sealed class ChannelReplyRouter : ITurnEventSink
{
    private readonly ReliableDelivery _delivery;
    private readonly TypingIndicator _typing;
    private readonly ILogger<ChannelReplyRouter> _logger;
    private readonly ILaneRepository? _lanes;
    private readonly ConcurrentDictionary<string, StringBuilder> _buffers = new(StringComparer.Ordinal);

    /// <summary>turnId → 回投地址（<c>turn.started</c> 时缓存；<c>turn.tool</c> 事件不带地址）。</summary>
    private readonly ConcurrentDictionary<string, string> _targets = new(StringComparer.Ordinal);

    /// <summary>turnId → 已经发出的干净正文（后续只发它之后的尾部，保证不重不漏）。</summary>
    private readonly ConcurrentDictionary<string, string> _sentPrefixes = new(StringComparer.Ordinal);

    /// <summary>Lane → 是否在工具边界先发一段（按 Lane 查一次仓库后缓存）。</summary>
    private readonly ConcurrentDictionary<string, bool> _toolBoundaryLanes = new(StringComparer.Ordinal);

    /// <summary>创建回帖旁路。</summary>
    /// <param name="delivery">投递（带台账）。</param>
    /// <param name="typing">「正在输入」持续器（轮次开始刷、结束停）。</param>
    /// <param name="logger">日志。</param>
    /// <param name="lanes">Lane 仓库（判定是否 Mattermost 工作 Lane；不传 = 不启用工具边界先发）。</param>
    public ChannelReplyRouter(
        ReliableDelivery delivery,
        TypingIndicator typing,
        ILogger<ChannelReplyRouter> logger,
        ILaneRepository? lanes = null)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(typing);
        ArgumentNullException.ThrowIfNull(logger);
        _delivery = delivery;
        _typing = typing;
        _logger = logger;
        _lanes = lanes;
    }

    /// <inheritdoc />
    public async ValueTask PublishAsync(
        string eventName,
        object payload,
        CancellationToken cancellationToken = default)
    {
        switch (eventName)
        {
            case RpcEvents.TurnStarted when payload is TurnStartedEvent started:
                // 排队/合并后真正开跑时补一次 Start：入站时已经开刷的不受影响（同 key 复用）
                _typing.Start(started.LaneId, started.ReplyTarget);
                // 回投地址只在 started/completed/failed 上带，工具边界先发要靠这里缓存的地址
                if (!string.IsNullOrEmpty(started.ReplyTarget))
                {
                    _targets[started.TurnId] = started.ReplyTarget;
                }

                break;

            case RpcEvents.TurnDelta when payload is TurnDeltaEvent delta:
                _buffers.GetOrAdd(delta.TurnId, static _ => new StringBuilder()).Append(delta.Delta);
                break;

            case RpcEvents.TurnTool when payload is TurnToolEvent tool:
                await FlushToolBoundaryAsync(tool, cancellationToken).ConfigureAwait(false);
                break;

            case RpcEvents.TurnCompleted when payload is TurnCompletedEvent completed:
                await FinishAsync(
                        completed.TurnId,
                        completed.LaneId,
                        completed.SessionId,
                        completed.ReplyTarget,
                        null,
                        completed.Attachments,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;

            case RpcEvents.TurnFailed when payload is TurnFailedEvent failed:
                await FinishAsync(
                        failed.TurnId,
                        failed.LaneId,
                        failed.SessionId,
                        failed.ReplyTarget,
                        $"（这一轮没跑完：{failed.Message}）",
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// 工具调用边界：把该轮已攒的正文发成独立一条，只对 **Mattermost 工作 Lane** 生效
    /// （其它 Lane 维持轮末整条发；微信怕配额、RP 已有轮末按空行拆，都不动）。
    /// 桌面发起/主动轮次没有回投地址，跳过。
    /// </summary>
    private async Task FlushToolBoundaryAsync(TurnToolEvent tool, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(tool.LaneId)
            || !_targets.TryGetValue(tool.TurnId, out var target))
        {
            return;
        }

        if (!await IsToolBoundaryLaneAsync(tool.LaneId, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        if (!_buffers.TryGetValue(tool.TurnId, out var buffer) || buffer.Length == 0)
        {
            return;
        }

        // 扣住末尾没成形的标签（可能被切在相邻 delta 里），等内容齐了再发
        var cleaned = MessageText.CleanReply(HoldBackPartialTag(buffer.ToString()));
        var sent = _sentPrefixes.GetOrAdd(tool.TurnId, static _ => string.Empty);
        if (!cleaned.StartsWith(sent, StringComparison.Ordinal))
        {
            // 理论上不会发生（缓冲只增不减、清洗是确定的）：等轮末兜底，宁可晚发也不发错乱片段
            _logger.LogWarning("工具边界已发前缀对不上，暂不发送：{TurnId}", tool.TurnId);
            return;
        }

        var tail = cleaned[sent.Length..].TrimStart();
        if (tail.Length == 0)
        {
            return;
        }

        // 与轮末同一套去向规则：RP 的事件 sessionId 是 Lane id 占位，工作模式才是真会话
        var sessionId = string.Equals(tool.SessionId, tool.LaneId, StringComparison.Ordinal)
            ? null
            : tool.SessionId;

        await _delivery
            .SendTextAsync(tool.LaneId, sessionId, target, tail, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        _sentPrefixes[tool.TurnId] = cleaned;
        _logger.LogInformation(
            "工具边界回帖到 {LaneId} / {Target}（{Length} 字）",
            tool.LaneId,
            target,
            tail.Length);
    }

    /// <summary>该 Lane 是否启用工具边界先发（Mattermost + 工作模式；结果按 Lane 缓存）。</summary>
    private async Task<bool> IsToolBoundaryLaneAsync(string laneId, CancellationToken cancellationToken)
    {
        if (_lanes is null)
        {
            return false;
        }

        if (_toolBoundaryLanes.TryGetValue(laneId, out var cached))
        {
            return cached;
        }

        var lane = await _lanes.GetAsync(laneId, cancellationToken).ConfigureAwait(false);
        var enabled = lane is { Mode: Mode.Work, Channel: LaneChannel.Mattermost };
        _toolBoundaryLanes[laneId] = enabled;
        return enabled;
    }

    /// <summary>末尾可能是个被 delta 切开的标签开头（如 <c>&lt;InnerVo</c>）：整段扣住不发，等下一轮。</summary>
    private static string HoldBackPartialTag(string raw)
    {
        var cut = raw.LastIndexOf('<');
        return cut >= 0 && raw.IndexOf('>', cut) < 0 ? raw[..cut] : raw;
    }

    private async Task FinishAsync(
        string turnId,
        string? laneId,
        string? eventSessionId,
        string? replyTarget,
        string? text,
        IReadOnlyList<MessageAttachment>? attachments,
        CancellationToken cancellationToken)
    {
        _buffers.TryRemove(turnId, out var buffer);
        _targets.TryRemove(turnId, out _);
        _sentPrefixes.TryRemove(turnId, out var sent);

        // 桌面发起的轮次、主动消息的轮次都没有回投地址，这里直接跳过
        if (string.IsNullOrEmpty(laneId) || string.IsNullOrEmpty(replyTarget))
        {
            return;
        }

        await StopTypingAsync(laneId, replyTarget, cancellationToken).ConfigureAwait(false);

        // text 非空 = 失败通知：独立成一条，不和轮内已发/未发的正文拼；
        // 正常完成取轮内全文、扣掉工具边界已发的前缀——发过的内容绝不重复第二遍。
        var body = text is not null
            ? MessageText.CleanReply(text)
            : TakeTail(turnId, MessageText.CleanReply(buffer?.ToString()), sent);

        if (body.Length == 0 && attachments is not { Count: > 0 })
        {
            return;
        }

        // RP 的事件 sessionId 是 Lane id 占位；工作模式才是真会话
        var sessionId = string.Equals(eventSessionId, laneId, StringComparison.Ordinal)
            ? null
            : eventSessionId;

        if (body.Length > 0)
        {
            await _delivery
                .SendTextAsync(laneId, sessionId, replyTarget, body, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            _logger.LogInformation("已回帖到 {LaneId} / {Target}（{Length} 字）", laneId, replyTarget, body.Length);
        }

        // 出站附件（语音/图片/文件）：正文之后逐个传文件，每张单独一条台账
        if (attachments is { Count: > 0 })
        {
            foreach (var attachment in attachments)
            {
                await _delivery
                    .SendFileAsync(
                        laneId,
                        sessionId,
                        replyTarget,
                        attachment.Path,
                        caption: null,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            _logger.LogInformation(
                "已回传 {Count} 个附件到 {LaneId} / {Target}",
                attachments.Count,
                laneId,
                replyTarget);
        }
    }

    /// <summary>
    /// 全文里还没发过的尾部。前缀对不上（理论上不会发生）就发整段兜底——
    /// 宁可重复一点也不能把最终答复漏掉。
    /// </summary>
    private string TakeTail(string turnId, string cleaned, string? sent)
    {
        if (string.IsNullOrEmpty(sent) || cleaned.Length == 0)
        {
            return cleaned;
        }

        if (!cleaned.StartsWith(sent, StringComparison.Ordinal))
        {
            _logger.LogWarning("已发前缀对不上，轮末发整段兜底：{TurnId}", turnId);
            return cleaned;
        }

        return cleaned[sent.Length..].TrimStart();
    }

    /// <summary>回合结束停 typing（成对调用；渠道自动过期的实现是空操作）。</summary>
    private Task StopTypingAsync(string laneId, string target, CancellationToken cancellationToken)
        => _typing.StopAsync(laneId, target, cancellationToken);
}
