using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Shoyee.Agent.Models;

/// <summary>
/// 模型端点故障转移：按顺序试，前一个抛异常（网络错误 / 5xx / 超时）就换下一个；
/// 已经有部分内容流出来之后不再切换（避免用户看到两段不同模型的回答）。
///
/// 只负责「换端点」，不改请求内容——所以备用端点必须是同协议的 OpenAI 兼容服务。
/// </summary>
public sealed class FallbackChatClient : DelegatingChatClient
{
    private readonly IReadOnlyList<IChatClient> _clients;
    private readonly ILogger _logger;

    /// <summary>创建故障转移客户端。</summary>
    /// <param name="clients">依次尝试的客户端（至少一个）。</param>
    /// <param name="logger">日志。</param>
    public FallbackChatClient(IReadOnlyList<IChatClient> clients, ILogger logger)
        : base(First(clients))
    {
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(logger);
        if (clients.Count == 0)
        {
            throw new ArgumentException("至少需要一个模型客户端", nameof(clients));
        }

        _clients = clients;
        _logger = logger;
    }

    /// <inheritdoc />
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var list = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();
        Exception? last = null;
        for (var i = 0; i < _clients.Count; i++)
        {
            try
            {
                var response = await _clients[i].GetResponseAsync(list, options, cancellationToken).ConfigureAwait(false);
                if (i > 0)
                {
                    _logger.LogInformation("模型端点 {Index}/{Count} 应答（主端点不可用）", i + 1, _clients.Count);
                }

                return response;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                _logger.LogWarning(
                    ex,
                    "模型端点 {Index}/{Count} 失败，{Next}",
                    i + 1,
                    _clients.Count,
                    i + 1 < _clients.Count ? "换下一个" : "没有备用了");
            }
        }

        throw last!;
    }

    /// <inheritdoc />
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var list = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();
        for (var i = 0; i < _clients.Count; i++)
        {
            var emitted = false;
            Exception? failure = null;
            var updates = _clients[i].GetStreamingResponseAsync(list, options, cancellationToken);
            await using var enumerator = updates.GetAsyncEnumerator(cancellationToken);
            while (true)
            {
                ChatResponseUpdate current;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                    {
                        if (emitted)
                        {
                            yield break;
                        }

                        // 一个字都没吐就结束了：当成失败，换下一个端点。
                        failure = new InvalidOperationException("模型返回了空响应");
                        break;
                    }

                    current = enumerator.Current;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failure = ex;
                    break;
                }

                emitted = true;
                yield return current;
            }

            if (failure is null)
            {
                if (i > 0)
                {
                    _logger.LogInformation("模型端点 {Index}/{Count} 应答（主端点不可用）", i + 1, _clients.Count);
                }

                yield break;
            }

            _logger.LogWarning(
                failure,
                "模型端点 {Index}/{Count} 流式中失败，{Next}",
                i + 1,
                _clients.Count,
                i + 1 < _clients.Count && !emitted ? "换下一个" : "不再切换");
            if (emitted || i + 1 >= _clients.Count)
            {
                throw failure;
            }
        }
    }

    private static IChatClient First(IReadOnlyList<IChatClient> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);
        return clients.Count > 0 ? clients[0] : throw new ArgumentException("至少需要一个模型客户端", nameof(clients));
    }
}
