using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Options;
using Shoyee.Handlers.Commands;
using Shoyee.Handlers.Tests.TestSupport;
using Shoyee.Storage.Abstractions;
using Xunit;

namespace Shoyee.Handlers.Tests;

/// <summary><c>/heartbeat</c>：只角色模式、只读展示心跳参数与当前状态。</summary>
public sealed class HeartbeatCommandTests
{
    [Fact]
    public async Task Roleplay_ShowsHeartbeatState()
    {
        var states = new FakeStateRepository();
        states.Items.Add(new StateRecord(
            "longing", "思念", "42", null, false, DateTimeOffset.Now.AddMinutes(-5)));
        states.Items.Add(new StateRecord(
            StateKeys.LastUserMessageAt,
            "最后互动",
            DateTimeOffset.Now.AddMinutes(-12).ToString("O"),
            null,
            false,
            DateTimeOffset.Now.AddMinutes(-12)));
        var command = new HeartbeatCommand(BuildConfig(enabled: true), states);

        var reply = await command.HandleAsync(
            new CommandContext("mm:roleplay", "mm:roleplay", string.Empty, Mode.Roleplay));

        Assert.Contains("心跳：启用", reply);
        Assert.Contains("每 45–75 分钟", reply);
        Assert.Contains("思念：42/100", reply);
        Assert.Contains("触发线 80", reply);
        Assert.Contains("心跳更新：", reply);
        Assert.Contains("5 分钟前", reply);
        Assert.Contains("闲置：12 分钟", reply);
        Assert.Contains("分区：", reply);
    }

    [Fact]
    public async Task Disabled_SaysSo()
    {
        var command = new HeartbeatCommand(BuildConfig(enabled: false), new FakeStateRepository());

        var reply = await command.HandleAsync(
            new CommandContext("mm:roleplay", "mm:roleplay", string.Empty, Mode.Roleplay));

        Assert.Contains("心跳未启用", reply);
    }

    [Fact]
    public async Task Work_Refuses()
    {
        var command = new HeartbeatCommand(BuildConfig(enabled: true), new FakeStateRepository());

        var reply = await command.HandleAsync(
            new CommandContext("mm:work", "ses_1", string.Empty, Mode.Work));

        Assert.Contains("角色模式", reply);
    }

    private static WorkspaceConfig BuildConfig(bool enabled)
    {
        var main = new ModelEndpoint("http://localhost:1/v1", "main-model", "MAIN_KEY");
        var small = new ModelEndpoint("http://localhost:1/v1", "small-model", "SMALL_KEY");
        return new WorkspaceConfig(
            "/tmp/shoyee-heartbeat",
            new ModelProfiles(main, small),
            new ChannelAccounts(),
            new ProactiveOptions(new HeartbeatOptions(Enabled: enabled)),
            new ToolOptions());
    }
}
