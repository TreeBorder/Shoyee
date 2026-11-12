using Microsoft.Extensions.AI;

namespace Shoyee.Agent.Tests.TestSupport;

/// <summary>按预设行为抛错或返回，用来验证故障转移；不连网络。</summary>
internal sealed class ScriptedChatClient : IChatClient
{
    private readonly Exception? _failureBeforeFirstUpdate;
    private readonly Exception? _failureAfterFirstUpdate;
    private readonly string _reply;

    private ScriptedChatClient(
        string reply,
        Exception? failureBeforeFirstUpdate = null,
        Exception? failureAfterFirstUpdate = null)
    {
        _reply = reply;
        _failureBeforeFirstUpdate = failureBeforeFirstUpdate;
        _failureAfterFirstUpdate = failureAfterFirstUpdate;
    }

    public int Calls { get; private set; }

    /// <summary>立即失败（模拟 5xx / 连不上 / 超时）。</summary>
    public static ScriptedChatClient Fails(Exception failure) => new(string.Empty, failureBeforeFirstUpdate: failure);

    /// <summary>先吐一段再失败（模拟流式断掉）。</summary>
    public static ScriptedChatClient FailsMidStream(Exception failure) => new(string.Empty, failureAfterFirstUpdate: failure);

    /// <summary>正常应答。</summary>
    public static ScriptedChatClient Answers(string reply) => new(reply);

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        if (_failureBeforeFirstUpdate is not null)
        {
            throw _failureBeforeFirstUpdate;
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, _reply)));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls++;
        if (_failureBeforeFirstUpdate is not null)
        {
            throw _failureBeforeFirstUpdate;
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, _reply);
        await Task.CompletedTask;
        if (_failureAfterFirstUpdate is not null)
        {
            throw _failureAfterFirstUpdate;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceType == typeof(IChatClient) ? this : null;

    public void Dispose()
    {
    }
}
