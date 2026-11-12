using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Shoyee.Contracts.Abstractions;

namespace Shoyee.Channels.Core;

/// <summary>
/// 「正在输入」的持续器：一轮没结束时，按渠道的过期节奏反复发 typing。
///
/// 为什么不是发一次了事：Mattermost 的 typing 事件约 5s 自动过期，微信同样不是常驻；
/// 一轮里思考、工具调用往往远超 5s，只发一次会在中途消失。这里按
/// <see cref="DefaultRefreshInterval"/> 刷新，轮次结束/挂起审批时才停。
///
/// 同一个 Lane + 回投地址只保留一个刷新循环：合并进下一轮的消息重复 Start 不会叠加；
/// 渠道不支持 typing 时直接忽略。
/// </summary>
public sealed class TypingIndicator : IDisposable
{
    private static readonly TimeSpan DefaultRefreshInterval = TimeSpan.FromSeconds(3);

    private readonly IReadOnlyDictionary<string, IChannelAdapter> _adapters;
    private readonly TimeSpan _refreshInterval;
    private readonly ILogger<TypingIndicator> _logger;
    private readonly ConcurrentDictionary<(string LaneId, string Target), Loop> _loops = new();

    /// <summary>创建持续器。</summary>
    /// <param name="adapters">渠道适配器（按 Lane 找 typing 实现）。</param>
    /// <param name="logger">日志。</param>
    /// <param name="refreshInterval">刷新间隔；默认 3s（渠道约 5s 过期，留出余量）。</param>
    public TypingIndicator(
        IEnumerable<IChannelAdapter> adapters,
        ILogger<TypingIndicator> logger,
        TimeSpan? refreshInterval = null)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        ArgumentNullException.ThrowIfNull(logger);
        _adapters = adapters.ToDictionary(static a => a.LaneId, StringComparer.Ordinal);
        _logger = logger;
        _refreshInterval = refreshInterval ?? DefaultRefreshInterval;
    }

    /// <summary>
    /// 开始（或复用）该回投地址的 typing。立即发一次，之后持续刷新直到 <see cref="StopAsync"/>。
    /// </summary>
    /// <param name="laneId">Lane id。</param>
    /// <param name="target">回投地址。</param>
    public void Start(string? laneId, string? target)
    {
        if (string.IsNullOrEmpty(laneId)
            || string.IsNullOrEmpty(target)
            || !_adapters.TryGetValue(laneId, out var adapter)
            || adapter is not ITypingChannel typing)
        {
            return;
        }

        var key = (laneId, target);
        if (_loops.ContainsKey(key))
        {
            return; // 已经在刷，别叠加循环
        }

        var loop = new Loop();
        if (!_loops.TryAdd(key, loop))
        {
            loop.Cts.Dispose();
            return;
        }

        _ = RunAsync(key, loop, typing, target);
    }

    /// <summary>
    /// 停止该回投地址的 typing：先掐掉刷新循环，再发一次渠道的 stop（自动过期的渠道是空操作）。
    /// 没有在刷的循环时也会发 stop，保证「本来就在转圈」的情况能被收掉。
    /// </summary>
    /// <param name="laneId">Lane id。</param>
    /// <param name="target">回投地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public async Task StopAsync(string? laneId, string? target, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(laneId) || string.IsNullOrEmpty(target))
        {
            return;
        }

        if (_loops.TryRemove((laneId, target), out var loop))
        {
            loop.Cts.Cancel();
            await loop.Completion.Task.ConfigureAwait(false);
        }

        if (!_adapters.TryGetValue(laneId, out var adapter) || adapter is not ITypingChannel typing)
        {
            return;
        }

        try
        {
            await typing.StopTypingAsync(target, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // typing 是锦上添花：停失败也不能挡回帖
            _logger.LogDebug(ex, "停止 typing 失败：{LaneId}", laneId);
        }
    }

    /// <summary>停机时掐掉所有刷新循环（不等待、不再发渠道 stop）。</summary>
    public void Dispose()
    {
        foreach (var (key, loop) in _loops)
        {
            if (_loops.TryRemove(key, out _))
            {
                loop.Cts.Cancel();
            }
        }
    }

    private async Task RunAsync(
        (string LaneId, string Target) key,
        Loop loop,
        ITypingChannel typing,
        string target)
    {
        var token = loop.Cts.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await typing.SendTypingAsync(target, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "typing 信号失败：{LaneId}", key.LaneId);
                }

                try
                {
                    await Task.Delay(_refreshInterval, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            _loops.TryRemove(key, out _);
            loop.Completion.TrySetResult();
            loop.Cts.Dispose();
        }
    }

    private sealed class Loop
    {
        public CancellationTokenSource Cts { get; } = new();

        public TaskCompletionSource Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
