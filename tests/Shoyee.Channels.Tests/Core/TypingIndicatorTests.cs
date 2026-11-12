using Microsoft.Extensions.Logging.Abstractions;
using Shoyee.Channels.Core;
using Shoyee.Channels.Tests.TestSupport;
using Xunit;

namespace Shoyee.Channels.Tests.Core;

/// <summary>typing 持续器：按间隔刷新、同 key 不叠循环、Stop 后不再发。</summary>
public sealed class TypingIndicatorTests
{
    private const string Lane = "mattermost:work";
    private const string Target = "mm:channel:c1:root";

    [Fact]
    public async Task Start_RefreshesUntilStopped()
    {
        var channel = new RecordingTypingChannel(Lane);
        using var indicator = new TypingIndicator(
            [channel],
            NullLogger<TypingIndicator>.Instance,
            TimeSpan.FromMilliseconds(20));

        indicator.Start(Lane, Target);

        Assert.True(await channel.WaitForStartsAsync(3, TimeSpan.FromSeconds(2)));
        Assert.Equal([Target], channel.Starts.Distinct());

        await indicator.StopAsync(Lane, Target);

        var startsAfterStop = channel.StartCount;
        await Task.Delay(80);
        Assert.Equal(startsAfterStop, channel.StartCount);
        Assert.Equal(1, channel.StopCount);
    }

    [Fact]
    public async Task Start_SameLaneAndTarget_DoesNotStackLoops()
    {
        var channel = new RecordingTypingChannel(Lane);
        using var indicator = new TypingIndicator(
            [channel],
            NullLogger<TypingIndicator>.Instance,
            TimeSpan.FromSeconds(5));

        indicator.Start(Lane, Target);
        indicator.Start(Lane, Target);
        indicator.Start(Lane, Target);
        await Task.Delay(30);

        Assert.Equal(1, channel.StartCount);
        await indicator.StopAsync(Lane, Target);
    }

    [Fact]
    public async Task Start_CanRestartAfterStop()
    {
        var channel = new RecordingTypingChannel(Lane);
        using var indicator = new TypingIndicator(
            [channel],
            NullLogger<TypingIndicator>.Instance,
            TimeSpan.FromSeconds(5));

        indicator.Start(Lane, Target);
        await Task.Delay(20);
        await indicator.StopAsync(Lane, Target);

        indicator.Start(Lane, Target);
        await Task.Delay(20);
        await indicator.StopAsync(Lane, Target);

        Assert.Equal(2, channel.StartCount);
        Assert.Equal(2, channel.StopCount);
    }

    [Fact]
    public async Task UnknownLane_IsIgnored()
    {
        var channel = new RecordingTypingChannel(Lane);
        using var indicator = new TypingIndicator(
            [channel],
            NullLogger<TypingIndicator>.Instance,
            TimeSpan.FromSeconds(5));

        indicator.Start("wechat:work", Target);
        await indicator.StopAsync("wechat:work", Target);

        Assert.Equal(0, channel.StartCount);
    }
}
