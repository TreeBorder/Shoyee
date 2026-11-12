using System.Text.Json;
using Avalonia.Layout;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Dtos;
using Shoyee.Desktop.Rpc;
using Shoyee.Desktop.ViewModels;
using Shoyee.Desktop.ViewModels.Items;
using Xunit;

namespace Shoyee.Desktop.Tests;

/// <summary>会话列表的创建时间筛选。</summary>
public sealed class WorkViewModelTests
{
    [Fact]
    public void FiltersSessionsByCreatedAt()
    {
        var viewModel = new WorkViewModel();
        var now = DateTimeOffset.Now;
        viewModel.ReplaceSessions(
        [
            new SessionItem
            {
                Title = "今天的会话",
                Preview = "刚刚",
                Time = "刚刚",
                Source = "桌面",
                CreatedAt = now,
            },
            new SessionItem
            {
                Title = "十天前的会话",
                Preview = "十天前",
                Time = "十天前",
                Source = "桌面",
                CreatedAt = now.AddDays(-10),
            },
        ]);

        viewModel.SetSessionFilterCommand.Execute("Today");
        Assert.Contains(viewModel.VisibleSessions, session => session.Title == "今天的会话");
        Assert.DoesNotContain(viewModel.VisibleSessions, session => session.Title == "十天前的会话");
        Assert.Equal("今天", viewModel.SessionFilterLabel);

        viewModel.SetSessionFilterCommand.Execute("Last7Days");
        Assert.Contains(viewModel.VisibleSessions, session => session.Title == "今天的会话");
        Assert.DoesNotContain(viewModel.VisibleSessions, session => session.Title == "十天前的会话");

        viewModel.SetSessionFilterCommand.Execute("All");
        Assert.Equal(2, viewModel.VisibleSessions.Count);
        Assert.Equal("全部时间", viewModel.SessionFilterLabel);
    }

    [Fact]
    public void FiltersToolsAndReasoningAndShowsContextUsage()
    {
        var viewModel = new WorkViewModel();
        var session = viewModel.Sessions.First(item => item.Messages.Any(message => message.IsTool));
        viewModel.SelectedSession = session;

        Assert.True(viewModel.ContextUsedTokens > 0);
        Assert.True(viewModel.ContextUsagePercent > 0);
        Assert.Equal(1_000_000, viewModel.ContextLimitTokens);
        Assert.Equal(
            viewModel.ContextUsedTokens,
            viewModel.BodyTokens + viewModel.ReasoningTokens + viewModel.ToolTokens);

        // 上轮 API 的真实缓存命中率（样例快照来自 Secretary session_usage）
        Assert.True(viewModel.HasCacheUsage);
        Assert.True(viewModel.CacheHitPercent > 90);
        Assert.True(viewModel.IsCacheHigh);

        // 工具默认显示、每行默认折叠；思考默认隐藏
        Assert.Contains(viewModel.VisibleMessages, message => message.IsTool);
        Assert.DoesNotContain(viewModel.VisibleMessages, message => message.IsReasoning);
        Assert.All(viewModel.VisibleMessages.Where(message => message.IsTool), message => Assert.False(message.IsExpanded));

        viewModel.ToggleToolCallsCommand.Execute(null);
        Assert.DoesNotContain(viewModel.VisibleMessages, message => message.IsTool);

        viewModel.ToggleReasoningCommand.Execute(null);
        Assert.Contains(viewModel.VisibleMessages, message => message.IsReasoning);

        // 气泡宽度：当前款 620，平铺时放宽并撑满
        var assistant = viewModel.VisibleMessages.First(message => message.IsAssistant);
        Assert.False(viewModel.IsWideBubbles);
        Assert.Equal(620, assistant.BubbleMaxWidth);
        viewModel.ToggleBubbleWidthCommand.Execute(null);
        Assert.True(viewModel.IsWideBubbles);
        Assert.Equal(4000, assistant.BubbleMaxWidth);
        Assert.Equal(HorizontalAlignment.Stretch, assistant.BubbleHorizontalAlignment);

        viewModel.UpdateModel("test-model", "https://example.com", 32_000);
        Assert.Equal("test-model", viewModel.ModelName);
        Assert.Equal(32_000, viewModel.ContextLimitTokens);

        // 在本地追加一条用户消息，验证发送快捷键走的命令
        viewModel.Draft = "hello";
        viewModel.SendCommand.Execute(null);
        Assert.Equal("", viewModel.Draft);
        Assert.Contains(viewModel.VisibleMessages, message => message.IsUser && message.Text == "hello");
    }

    [Fact]
    public void ContextColorsUseAbsoluteTokenThresholds()
    {
        Assert.True(Colorize(150_000).IsContextGreen);
        Assert.True(Colorize(300_000).IsContextYellow);
        Assert.True(Colorize(500_000).IsContextRed);
        Assert.False(Colorize(500_000).IsContextElectric);
        Assert.True(Colorize(650_000).IsContextElectric);
    }

    private static WorkViewModel Colorize(int tokens)
    {
        var viewModel = new WorkViewModel();
        viewModel.SelectedSession = new SessionItem
        {
            Title = "上下文阈值",
            Preview = "",
            Time = "刚刚",
            Source = "桌面",
            CreatedAt = DateTimeOffset.Now,
            Messages =
            [
                new ChatMessageItem
                {
                    Kind = ChatEntryKind.Tool,
                    ToolName = "test",
                    Detail = new string('a', tokens * 4),
                },
            ],
        };
        return viewModel;
    }

    [Fact]
    public void CacheHitColorsUseGreenYellowRedThresholds()
    {
        var viewModel = new WorkViewModel();
        viewModel.SelectedSession = UsageSession(1000, 950);
        Assert.True(viewModel.IsCacheHigh);
        Assert.False(viewModel.IsCacheMedium);

        viewModel.SelectedSession = UsageSession(1000, 850);
        Assert.True(viewModel.IsCacheMedium);

        viewModel.SelectedSession = UsageSession(1000, 500);
        Assert.True(viewModel.IsCacheLow);

        viewModel.SelectedSession = UsageSession(0, 0);
        Assert.False(viewModel.HasCacheUsage);
        Assert.Equal("—", viewModel.CacheHitText);
    }

    [Fact]
    public async Task 新对话_发第一条消息才建会话()
    {
        var gateway = new FakeGateway();
        var viewModel = new WorkViewModel();
        viewModel.AttachGateway(gateway);
        await viewModel.RefreshSessionsAsync();

        viewModel.NewSessionCommand.Execute(null);

        // 点「新对话」只进草稿态：列表不变、库里也不建
        Assert.Empty(gateway.Created);
        Assert.Empty(viewModel.Sessions);
        Assert.Null(viewModel.SelectedSession);
        Assert.Equal("新对话", viewModel.HeaderTitle);

        viewModel.Draft = "第一条";
        await viewModel.SendCommand.ExecuteAsync(null);

        var detail = Assert.Single(gateway.Created);
        Assert.Equal((detail.Id, "第一条"), Assert.Single(gateway.Sent));
        Assert.Equal(detail.Id, viewModel.SelectedSession!.Id);
        Assert.Contains(viewModel.Sessions, session => session.Id == detail.Id);
        Assert.Contains(viewModel.VisibleMessages, message => message.IsUser && message.Text == "第一条");
        Assert.Equal("", viewModel.Draft);
    }

    [Fact]
    public async Task 新对话_建会话失败时草稿不丢()
    {
        var gateway = new FakeGateway { FailCreate = true };
        var viewModel = new WorkViewModel();
        viewModel.AttachGateway(gateway);
        await viewModel.RefreshSessionsAsync();

        viewModel.NewSessionCommand.Execute(null);
        viewModel.Draft = "第一条";
        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Empty(gateway.Sent);
        Assert.Empty(gateway.Created);
        Assert.Equal("第一条", viewModel.Draft);
    }

    [Fact]
    public async Task 删除对话_先确认再从列表移除()
    {
        var gateway = new FakeGateway();
        gateway.Sessions.Add(Summary("ses_old", "旧会话", hoursAgo: 5));
        var viewModel = new WorkViewModel();
        viewModel.AttachGateway(gateway);
        await viewModel.RefreshSessionsAsync();
        Assert.Equal("ses_old", viewModel.SelectedSession!.Id);

        viewModel.RequestDeleteSessionCommand.Execute(null);
        Assert.True(viewModel.HasPendingDelete);
        Assert.Empty(gateway.Deleted);

        await viewModel.ConfirmDeleteSessionCommand.ExecuteAsync(null);

        Assert.Equal("ses_old", Assert.Single(gateway.Deleted));
        Assert.Empty(viewModel.Sessions);
        Assert.False(viewModel.HasPendingDelete);
        Assert.Null(viewModel.SelectedSession);
    }

    [Fact]
    public async Task 置顶排到最前_收藏只做标记不改排序()
    {
        var gateway = new FakeGateway();
        gateway.Sessions.Add(Summary("ses_old", "旧会话", hoursAgo: 5));
        gateway.Sessions.Add(Summary("ses_new", "新会话", hoursAgo: 1));
        var viewModel = new WorkViewModel();
        viewModel.AttachGateway(gateway);
        await viewModel.RefreshSessionsAsync();

        Assert.Equal(new[] { "ses_new", "ses_old" }, viewModel.VisibleSessions.Select(s => s.Id).ToArray());

        // 旧会话置顶 → 排到最前
        viewModel.SelectedSession = viewModel.Sessions.First(s => s.Id == "ses_old");
        await viewModel.TogglePinSessionCommand.ExecuteAsync(null);

        Assert.Equal(("ses_old", true), Assert.Single(gateway.Pins));
        Assert.True(viewModel.Sessions.First(s => s.Id == "ses_old").IsPinned);
        Assert.Equal("ses_old", viewModel.VisibleSessions[0].Id);
        Assert.Equal("取消置顶", viewModel.PinMenuHeader);

        // 新会话收藏 → 打星但不改排序
        viewModel.SelectedSession = viewModel.Sessions.First(s => s.Id == "ses_new");
        await viewModel.ToggleFavoriteSessionCommand.ExecuteAsync(null);

        Assert.Equal(("ses_new", true), Assert.Single(gateway.Favorites));
        Assert.True(viewModel.Sessions.First(s => s.Id == "ses_new").IsFavorite);
        Assert.Equal(new[] { "ses_old", "ses_new" }, viewModel.VisibleSessions.Select(s => s.Id).ToArray());
        Assert.Equal("取消收藏", viewModel.FavoriteMenuHeader);
    }

    private static SessionSummary Summary(string id, string title, int hoursAgo)
    {
        var at = DateTimeOffset.Now.AddHours(-hoursAgo);
        return new SessionSummary(
            id,
            Mode.Work,
            LaneChannel.Desktop,
            null,
            title,
            false,
            at,
            at,
            0);
    }

    private sealed class FakeGateway : IWorkChatGateway
    {
        public bool IsConnected { get; set; } = true;

        public bool FailCreate { get; set; }

        public List<SessionSummary> Sessions { get; } = [];

        public List<SessionDetail> Created { get; } = [];

        public List<string> Deleted { get; } = [];

        public List<(string SessionId, bool Pinned)> Pins { get; } = [];

        public List<(string SessionId, bool Favorite)> Favorites { get; } = [];

        public List<(string SessionId, string Text)> Sent { get; } = [];

        public event Action<string, JsonElement>? EventReceived;

        /// <summary>测试用：推一条事件（同时让编译器别报「事件从未使用」）。</summary>
        public void Raise(string name, JsonElement payload) => EventReceived?.Invoke(name, payload);

        public Task<IReadOnlyList<SessionSummary>> ListSessionsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SessionSummary>>(Sessions);

        public Task<SessionMessagesResult> GetMessagesAsync(
            string sessionId,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new SessionMessagesResult([], false));

        public Task<SessionDetail> CreateSessionAsync(
            string? title = null,
            CancellationToken cancellationToken = default)
        {
            if (FailCreate)
            {
                throw new DaemonUnavailableException("create failed");
            }

            var at = DateTimeOffset.Now;
            var detail = new SessionDetail(
                $"ses_new{Created.Count + 1}",
                Mode.Work,
                LaneChannel.Desktop,
                null,
                title ?? "新的工作会话",
                false,
                at,
                at,
                0,
                $"desktop:work:ses_new{Created.Count + 1}",
                null,
                false);
            Created.Add(detail);
            return Task.FromResult(detail);
        }

        public Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            Deleted.Add(sessionId);
            return Task.CompletedTask;
        }

        public Task SetPinnedAsync(string sessionId, bool pinned, CancellationToken cancellationToken = default)
        {
            Pins.Add((sessionId, pinned));
            return Task.CompletedTask;
        }

        public Task SetFavoriteAsync(string sessionId, bool favorite, CancellationToken cancellationToken = default)
        {
            Favorites.Add((sessionId, favorite));
            return Task.CompletedTask;
        }

        public Task<string> SendTurnAsync(
            string sessionId,
            string text,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((sessionId, text));
            return Task.FromResult("trn_1");
        }

        public Task RespondApprovalAsync(
            string approvalId,
            ApprovalDecision decision,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task CancelTurnAsync(
            string sessionId,
            string? turnId = null,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<TtsSynthesizeResult> SynthesizeSpeechAsync(
            string text,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new TtsSynthesizeResult("asset_1", "/tmp/a.mp3", "audio/mpeg", 1));
    }

    private static SessionItem UsageSession(long input, long cached) => new()
    {
        Title = "缓存测试",
        Preview = "",
        Time = "刚刚",
        Source = "桌面",
        LastInputTokens = input,
        LastCachedInputTokens = cached,
        CreatedAt = DateTimeOffset.Now,
    };
}
