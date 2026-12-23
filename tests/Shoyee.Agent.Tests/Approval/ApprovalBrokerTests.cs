using Microsoft.Extensions.AI;
using Shoyee.Agent.Approval;
using Shoyee.Agent.Tests.TestSupport;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Options;
using Shoyee.Contracts.Rpc;
using Xunit;

namespace Shoyee.Agent.Tests.Approval;

public sealed class ApprovalBrokerTests
{
    [Fact]
    public async Task RequestAsync_PublishesRequest_AndApprovalResolvesBatch()
    {
        var sink = new RecordingTurnEventSink();
        using var broker = new ApprovalBroker(sink);
        var request = CreateRequest("req-1", "call-1", "shell_run", "rm -rf ./build");

        var pending = broker.RequestAsync("ses_1", "trn_1", "desktop:work", null, [request]);

        var raised = await sink.WaitForAsync(e => e.EventName == RpcEvents.ApprovalRequest);
        var dto = Assert.IsType<ApprovalRequestDto>(raised.Payload);
        Assert.Equal("shell_run", dto.ToolName);
        Assert.Equal("rm -rf ./build", dto.Command);
        Assert.Equal("desktop:work", dto.LaneId);
        Assert.True(broker.HasPending("ses_1"));

        Assert.True(await broker.ResolveAsync(dto.ApprovalId, ApprovalDecision.Approved, "desktop", "准了"));

        var contents = await pending;
        var response = Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents));
        Assert.True(response.Approved);
        Assert.False(broker.HasPending("ses_1"));

        var resolved = sink.Payloads<ApprovalResolvedDto>(RpcEvents.ApprovalResolved);
        Assert.Equal(ApprovalDecision.Approved, Assert.Single(resolved).Decision);
    }

    [Fact]
    public async Task RequestAsync_WithoutAnswer_ExpiresAndDenies()
    {
        var sink = new RecordingTurnEventSink();
        using var broker = new ApprovalBroker(sink, timeout: TimeSpan.FromMilliseconds(50));

        var contents = await broker.RequestAsync(
            "ses_1", "trn_1", null, null, [CreateRequest("req-1", "call-1", "shell_run", "ls")]);

        var response = Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents));
        Assert.False(response.Approved);
        Assert.False(broker.HasPending("ses_1"));

        var resolved = Assert.Single(sink.Payloads<ApprovalResolvedDto>(RpcEvents.ApprovalResolved));
        Assert.Equal(ApprovalDecision.Expired, resolved.Decision);
    }

    [Fact]
    public async Task RequestAsync_CancelledTurn_ResolvesAsDenied()
    {
        var sink = new RecordingTurnEventSink();
        using var broker = new ApprovalBroker(sink);
        using var cts = new CancellationTokenSource();

        var pending = broker.RequestAsync(
            "ses_1", "trn_1", null, null, [CreateRequest("req-1", "call-1", "shell_run", "ls")], cts.Token);

        await sink.WaitForAsync(e => e.EventName == RpcEvents.ApprovalRequest);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(broker.HasPending("ses_1"));
        Assert.Equal(
            ApprovalDecision.Expired,
            Assert.Single(sink.Payloads<ApprovalResolvedDto>(RpcEvents.ApprovalResolved)).Decision);
    }

    [Fact]
    public async Task ResolveAsync_UnknownApproval_ReturnsFalse()
    {
        using var broker = new ApprovalBroker(new RecordingTurnEventSink());

        Assert.False(await broker.ResolveAsync("apv_missing", ApprovalDecision.Approved, "desktop"));
    }

    [Fact]
    public async Task RequestAsync_BrokerLevelAutoApproval_ApprovesWorkspaceWriteWithoutPrompt()
    {
        var root = Path.Combine(Path.GetTempPath(), "shoyee-broker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "Workspace"));
        var file = Path.Combine(root, "Workspace", "a.md");
        File.WriteAllText(file, "x");

        try
        {
            var sink = new RecordingTurnEventSink();
            using var broker = new ApprovalBroker(sink, autoApproveConfig: BuildConfig(root));

            var contents = await broker.RequestAsync(
                "ses_1", "trn_1", null, null, [CreateFileRequest("req-1", "call-1", "file_access_replace", file)]);

            var response = Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents));
            Assert.True(response.Approved);
            Assert.False(broker.HasPending("ses_1"));
            Assert.Empty(sink.Payloads<ApprovalRequestDto>(RpcEvents.ApprovalRequest));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RequestAsync_BrokerLevelAutoApproval_ApprovesSafeCommand()
    {
        var root = Path.Combine(Path.GetTempPath(), "shoyee-broker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var sink = new RecordingTurnEventSink();
            using var broker = new ApprovalBroker(sink, autoApproveConfig: BuildConfig(root));

            var contents = await broker.RequestAsync(
                "ses_1", "trn_1", null, null, [CreateRequest("req-1", "call-1", "terminal", "ls -la")]);

            Assert.True(Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents)).Approved);
            Assert.False(broker.HasPending("ses_1"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RequestAsync_FileCallMissingPath_AutoDeniesWithoutPrompt()
    {
        var root = Path.Combine(Path.GetTempPath(), "shoyee-broker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            var sink = new RecordingTurnEventSink();
            using var broker = new ApprovalBroker(sink, autoApproveConfig: BuildConfig(root));

            var malformed = new ToolApprovalRequestContent(
                "req-1",
                new FunctionCallContent(
                    "call-1",
                    "file_access_write",
                    new Dictionary<string, object?> { ["content"] = "x", ["oldString"] = "a", ["newString"] = "b" }));

            var contents = await broker.RequestAsync("ses_1", "trn_1", null, null, [malformed]);

            Assert.False(Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents)).Approved);
            Assert.False(broker.HasPending("ses_1"));
            Assert.Empty(sink.Payloads<ApprovalRequestDto>(RpcEvents.ApprovalRequest));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RequestAsync_AutoApproveSession_ApprovesDangerousCommandWithoutPrompt()
    {
        var sink = new RecordingTurnEventSink();
        using var broker = new ApprovalBroker(sink);
        broker.SetAutoApprove("ses_1", true);

        Assert.True(broker.IsAutoApprove("ses_1"));
        Assert.False(broker.IsAutoApprove("ses_2"));

        var contents = await broker.RequestAsync(
            "ses_1", "trn_1", null, null, [CreateRequest("req-1", "call-1", "terminal", "rm -rf /")]);

        Assert.True(Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents)).Approved);
        Assert.False(broker.HasPending("ses_1"));
        Assert.Empty(sink.Payloads<ApprovalRequestDto>(RpcEvents.ApprovalRequest));

        broker.SetAutoApprove("ses_1", false);
        Assert.False(broker.IsAutoApprove("ses_1"));
    }

    [Fact]
    public async Task RequestAsync_AutoApproveIsPerSession_OtherSessionStillPrompts()
    {
        var sink = new RecordingTurnEventSink();
        using var broker = new ApprovalBroker(sink, timeout: TimeSpan.FromMilliseconds(50));
        broker.SetAutoApprove("ses_1", true);

        var contents = await broker.RequestAsync(
            "ses_2", "trn_2", null, null, [CreateRequest("req-2", "call-2", "terminal", "rm -rf /")]);

        Assert.False(Assert.IsType<ToolApprovalResponseContent>(Assert.Single(contents)).Approved);
        Assert.Single(sink.Payloads<ApprovalRequestDto>(RpcEvents.ApprovalRequest));
    }

    private static WorkspaceConfig BuildConfig(string root) => new(
        Root: root,
        Models: new ModelProfiles(
            new ModelEndpoint("http://localhost", "main", "MAIN_KEY"),
            new ModelEndpoint("http://localhost", "small", "SMALL_KEY")),
        Channels: new ChannelAccounts(),
        Proactive: new ProactiveOptions(new HeartbeatOptions()),
        Tools: new ToolOptions());

    private static ToolApprovalRequestContent CreateFileRequest(
        string requestId,
        string callId,
        string name,
        string path)
        => new(
            requestId,
            new FunctionCallContent(callId, name, new Dictionary<string, object?> { ["path"] = path }));

    private static ToolApprovalRequestContent CreateRequest(
        string requestId,
        string callId,
        string name,
        string command)
        => new(
            requestId,
            new FunctionCallContent(callId, name, new Dictionary<string, object?> { ["command"] = command }));
}
