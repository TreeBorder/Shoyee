using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Shoyee.Contracts.Options;
using Shoyee.Tools.Approval;
using Xunit;

namespace Shoyee.Tools.Tests.Approval;

public sealed class ToolApprovalRulesTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "shoyee-approval-" + Guid.NewGuid().ToString("N"));

    public ToolApprovalRulesTests()
        => Directory.CreateDirectory(Path.Combine(_root, "Workspace"));

    [Fact]
    public void FileWriteInsideWorkspace_IsAutoApproved()
    {
        var path = Path.Combine(_root, "Workspace", "交接说明.md");
        File.WriteAllText(path, "x");

        Assert.True(IsAutoApproved(BuildConfig(), "file_access_replace", path));
    }

    [Fact]
    public void FileWriteInsideNestedWorkspace_WithJsonElementArguments_IsAutoApproved()
    {
        var directory = Path.Combine(_root, "Workspace", "光伏统计表整理");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "交接说明.md");
        File.WriteAllText(path, "x");

        // 生产里 FunctionCallContent.Arguments 的值来自 JSON（JsonElement），不是 string
        var raw = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["newString"] = "a",
            ["oldString"] = "b",
            ["path"] = path,
        });
        var arguments = JsonSerializer.Deserialize<Dictionary<string, object?>>(raw)!;

        Assert.True(IsAutoApproved(BuildConfig(), "file_access_replace", arguments));
    }

    [Fact]
    public void FileWriteOutsideWorkspace_NeedsApproval()
    {
        var path = Path.Combine(Path.GetTempPath(), "shoyee-outside-" + Guid.NewGuid().ToString("N") + ".md");

        Assert.False(IsAutoApproved(BuildConfig(), "file_access_write", path));
    }

    [Fact]
    public void FileWriteInExtraRoot_IsAutoApproved()
    {
        var extra = Path.Combine(_root, "extra");
        Directory.CreateDirectory(extra);
        var path = Path.Combine(extra, "x.md");
        File.WriteAllText(path, "x");

        Assert.True(IsAutoApproved(BuildConfig(extraRoots: [extra]), "file_access_write", path));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static bool IsAutoApproved(WorkspaceConfig config, string tool, string path)
        => IsAutoApproved(config, tool, new Dictionary<string, object?> { ["path"] = path });

    private static bool IsAutoApproved(
        WorkspaceConfig config,
        string tool,
        IDictionary<string, object?> arguments)
    {
        var call = new FunctionCallContent(
            "call-" + Guid.NewGuid().ToString("N"),
            tool,
            arguments);
        var agent = new ChatClientAgent(new FakeChatClient(), instructions: "test");
        var context = new ToolAutoApprovalRuleContext(call, agent, session: null, requestMessages: [], agentRunOptions: null);
        var rule = ToolApprovalRules.WorkspacePathsAutoApprovalRule(config);
        return rule(context).AsTask().GetAwaiter().GetResult();
    }

    private sealed class FakeChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => AsyncEnumerable.Empty<ChatResponseUpdate>();

        public object? GetService(Type serviceType, object? serviceKey = null)
            => serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }

    private WorkspaceConfig BuildConfig(IReadOnlyList<string>? extraRoots = null) => new(
        Root: _root,
        Models: new ModelProfiles(
            new ModelEndpoint("http://localhost", "main", "MAIN_KEY"),
            new ModelEndpoint("http://localhost", "small", "SMALL_KEY")),
        Channels: new ChannelAccounts(),
        Proactive: new ProactiveOptions(new HeartbeatOptions()),
        Tools: new ToolOptions(AutoApproveRoots: extraRoots));
}
