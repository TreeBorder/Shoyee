using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Options;
using Shoyee.Handlers.Commands;
using Shoyee.Handlers.Tests.TestSupport;
using Shoyee.Storage.Abstractions;
using Xunit;

namespace Shoyee.Handlers.Tests;

/// <summary><c>/status</c>：两种模式都能用；确定性读模型配置、会话与真实用量，不问智能体。</summary>
public sealed class StatusCommandTests
{
    [Fact]
    public async Task Roleplay_ShowsModelsTimelineAndUsage()
    {
        var usage = new FakeUsageRepository
        {
            LastCall = new UsageCall(1_000, 100, 600, DateTimeOffset.UtcNow),
            Totals = new UsageTotals(2, 3_000, 500, 1_000, 2_000),
        };

        var reply = await Create(usage).HandleAsync(
            new CommandContext("mm:roleplay", "mm:roleplay", string.Empty, Mode.Roleplay));

        Assert.Contains("main-model", reply);
        Assert.Contains("small-model", reply);
        Assert.Contains("一条时间线", reply);
        Assert.Contains("1,000 token", reply);
        Assert.Contains("命中 600", reply);
        Assert.Contains("今日", reply);
        Assert.Contains("没有待处理", reply);
    }

    [Fact]
    public async Task Work_ShowsSessionDetailAndPendingApprovals()
    {
        var usage = new FakeUsageRepository
        {
            LastCall = new UsageCall(2_000, 200, 0, DateTimeOffset.UtcNow),
        };
        var approvals = new FakeApprovalConsole
        {
            Pending =
            {
                new(
                    "apv_1",
                    "ses_1",
                    "trn_1",
                    "terminal",
                    "ls",
                    Arguments: null,
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow.AddMinutes(10),
                    "mm:work"),
            },
        };

        var reply = await Create(usage, approvals).HandleAsync(
            new CommandContext("mm:work", "ses_1", string.Empty, Mode.Work));

        Assert.Contains("会话：会话", reply);
        Assert.Contains("消息 0 条", reply);
        Assert.Contains("1 项等你确认", reply);
        Assert.Contains("2,000 token", reply);
        Assert.Contains("今日：暂无用量", reply);
    }

    [Fact]
    public async Task Work_ShowsAutoApproveMode()
    {
        var approvals = new FakeApprovalConsole();
        approvals.SetAutoApprove("ses_1", true);

        var reply = await Create(new FakeUsageRepository(), approvals).HandleAsync(
            new CommandContext("mm:work", "ses_1", string.Empty, Mode.Work));

        Assert.Contains("免审批模式已开启", reply);
    }

    private static StatusCommand Create(
        FakeUsageRepository usage,
        FakeApprovalConsole? approvals = null)
        => new(
            BuildConfig(),
            new FakeSessionService(),
            usage,
            approvals ?? new FakeApprovalConsole());

    private static WorkspaceConfig BuildConfig()
    {
        var main = new ModelEndpoint("http://localhost:1/v1", "main-model", "MAIN_KEY");
        var small = new ModelEndpoint("http://localhost:1/v1", "small-model", "SMALL_KEY");
        return new WorkspaceConfig(
            "/tmp/shoyee-status",
            new ModelProfiles(main, small),
            new ChannelAccounts(),
            new ProactiveOptions(new HeartbeatOptions()),
            new ToolOptions());
    }

    private sealed class FakeUsageRepository : IUsageRepository
    {
        public UsageCall? LastCall { get; init; }

        public UsageTotals Totals { get; init; } = new(0, 0, 0, 0, 0);

        public Task AddAsync(
            string? sessionId,
            string? turnId,
            string purpose,
            string model,
            int inputTokens,
            int outputTokens,
            int cacheHitTokens,
            int cacheMissTokens,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsageTotals> GetTotalsAsync(
            DateTimeOffset from,
            DateTimeOffset to,
            string? sessionId = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Totals);

        public Task<UsageCall?> GetLastCallAsync(string sessionId, CancellationToken cancellationToken = default)
            => Task.FromResult(LastCall);
    }
}
