using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Shoyee.Agent.Models;
using Shoyee.Agent.Tests.TestSupport;
using Xunit;

namespace Shoyee.Agent.Tests.Models;

public sealed class FallbackChatClientTests
{
    [Fact]
    public async Task GetResponse_PrimaryFails_UsesFallback()
    {
        var primary = ScriptedChatClient.Fails(new HttpRequestException("503"));
        var fallback = ScriptedChatClient.Answers("备用的回答");
        using var client = new FallbackChatClient([primary, fallback], NullLogger.Instance);

        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "在吗")]);

        Assert.Equal("备用的回答", response.Text);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task GetResponse_AllFail_ThrowsLastFailure()
    {
        var last = new HttpRequestException("第二个也挂了");
        using var client = new FallbackChatClient(
            [ScriptedChatClient.Fails(new HttpRequestException("第一个挂了")), ScriptedChatClient.Fails(last)],
            NullLogger.Instance);

        var thrown = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "在吗")]));

        Assert.Same(last, thrown);
    }

    [Fact]
    public async Task Streaming_PrimaryFailsBeforeOutput_Switches()
    {
        var primary = ScriptedChatClient.Fails(new HttpRequestException("503"));
        var fallback = ScriptedChatClient.Answers("备用流");
        using var client = new FallbackChatClient([primary, fallback], NullLogger.Instance);

        var text = string.Empty;
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "在吗")]))
        {
            text += update.Text;
        }

        Assert.Equal("备用流", text);
        Assert.Equal(1, fallback.Calls);
    }

    [Fact]
    public async Task Streaming_PrimaryFailsAfterOutput_DoesNotSwitch()
    {
        var primary = ScriptedChatClient.FailsMidStream(new HttpRequestException("断流"));
        var fallback = ScriptedChatClient.Answers("不该出现");
        using var client = new FallbackChatClient([primary, fallback], NullLogger.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "在吗")]))
            {
            }
        });

        Assert.Equal(0, fallback.Calls);
    }
}
