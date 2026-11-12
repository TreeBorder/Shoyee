using Microsoft.Extensions.Logging.Abstractions;
using Shoyee.Channels.Core;
using Shoyee.Channels.Delivery;
using Shoyee.Channels.Tests.TestSupport;
using Shoyee.Contracts.Domain;
using Shoyee.Contracts.Dtos;
using Shoyee.Contracts.Rpc;
using Shoyee.Storage.Abstractions;
using Xunit;

namespace Shoyee.Channels.Tests.Core;

/// <summary>
/// 回帖旁路：整轮累积、轮末一次发出、失败给提示、去向随事件携带；
/// Mattermost 工作 Lane 在 <c>turn.tool</c> 边界先把中间正文发成独立一条。
/// </summary>
public sealed class ChannelReplyRouterTests
{
    private const string Lane = "mattermost:work";
    private const string Session = "ses_1";
    private const string Target = "mm:channel:c1:root";

    [Fact]
    public async Task Completed_SendsAccumulatedTextToOriginTarget()
    {
        var (router, sender, ledger) = Create();

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_1", Session, "你"));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_1", Session, "好"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_1"));

        Assert.Equal((Target, "你好"), Assert.Single(sender.Texts));
        Assert.Equal(Session, Assert.Single(ledger.Rows).SessionId);
    }

    [Fact]
    public async Task Completed_StripsEveryInnerVoiceBlock()
    {
        var (router, sender, _) = Create();

        // 标签可能被切在相邻 delta 里，最终按整轮正文清洗
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_iv", Session, "前半<InnerVoice>"));
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_iv", Session, "自检一</InnerVoice>中间<InnerVoice>自检二</InnerVoice>后半"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_iv"));

        Assert.Equal("前半中间后半", Assert.Single(sender.Texts).Text);
    }

    [Fact]
    public async Task Completed_SendsOnlyOnce()
    {
        var (router, sender, _) = Create();

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_1", Session, "在"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_1"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_1"));

        Assert.Single(sender.Texts);
    }

    [Fact]
    public async Task Completed_WithoutReplyTarget_SendsNothing()
    {
        var (router, sender, _) = Create();

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_desktop", "ses_desktop", "在"));
        await router.PublishAsync(
            RpcEvents.TurnCompleted,
            Completed("trn_desktop", sessionId: "ses_desktop", replyTarget: null));

        Assert.Empty(sender.Texts);
    }

    [Fact]
    public async Task ProactiveTurn_IsNeverMirroredToIm()
    {
        var (router, sender, _) = Create();

        // 主动轮次（心跳/cron）没有回投地址：即使和用户轮次落在同一条 Lane 上，也不能被误回帖
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_heartbeat", Lane, "想你了", Lane));
        await router.PublishAsync(
            RpcEvents.TurnCompleted,
            Completed("trn_heartbeat", sessionId: Lane, replyTarget: null));

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_user", Session, "在吗"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_user"));

        var sent = Assert.Single(sender.Texts);
        Assert.Equal("在吗", sent.Text);
    }

    [Fact]
    public async Task Completed_SendsOutboundAttachmentsAfterText()
    {
        var (router, sender, _) = Create();
        var voice = new MessageAttachment("/tmp/a.wav", "a.wav", "audio/wav", 10, AttachmentKind.Audio);
        var image = new MessageAttachment("/tmp/b.png", "b.png", "image/png", 20, AttachmentKind.Image);

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_att", Session, "给你"));
        await router.PublishAsync(
            RpcEvents.TurnCompleted,
            Completed("trn_att", attachments: [voice, image]));

        Assert.Equal("给你", Assert.Single(sender.Texts).Text);
        Assert.Equal(["/tmp/a.wav", "/tmp/b.png"], sender.Files.Select(f => f.FilePath));
        Assert.All(sender.Files, f => Assert.Equal(Target, f.Target));
    }

    [Fact]
    public async Task Completed_AttachmentsOnly_StillSendsFiles()
    {
        var (router, sender, _) = Create();
        var file = new MessageAttachment("/tmp/report.pdf", "report.pdf", "application/pdf", 1, AttachmentKind.File);

        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_file", attachments: [file]));

        Assert.Empty(sender.Texts);
        Assert.Single(sender.Files);
    }

    [Fact]
    public async Task Failed_SendsNoticeEvenWithoutText()
    {
        var (router, sender, _) = Create();

        await router.PublishAsync(
            RpcEvents.TurnFailed,
            new TurnFailedEvent("trn_2", Session, "busy", "已取消", Lane, Target));

        Assert.Contains("已取消", Assert.Single(sender.Texts).Text);
    }

    [Fact]
    public async Task EmptyBody_DoesNotPost()
    {
        var (router, sender, _) = Create();

        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_3"));

        Assert.Empty(sender.Texts);
    }

    [Fact]
    public async Task TwoTurns_UseTheirOwnTargets()
    {
        var (router, sender, _) = Create();

        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_a", Session, "一"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_a", replyTarget: "first"));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_b", Session, "二"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_b", replyTarget: "second"));

        Assert.Equal(["first", "second"], sender.Texts.Select(t => t.Target));
        Assert.Equal(["一", "二"], sender.Texts.Select(t => t.Text));
    }

    [Fact]
    public async Task TurnStarted_StartsTyping_AndCompletedStopsIt()
    {
        var channel = new RecordingTypingChannel(Lane);
        using var typing = new TypingIndicator(
            [channel],
            NullLogger<TypingIndicator>.Instance,
            TimeSpan.FromMilliseconds(20));
        var sender = new RecordingSender(Lane);
        var delivery = new ReliableDelivery(
            [sender],
            new InMemoryDeliveryRepository(),
            clock: new FixedClock(DateTimeOffset.UnixEpoch));
        var router = new ChannelReplyRouter(delivery, typing, NullLogger<ChannelReplyRouter>.Instance);

        await router.PublishAsync(
            RpcEvents.TurnStarted,
            new TurnStartedEvent("trn_typing", Session, Lane, Target));

        Assert.True(await channel.WaitForStartsAsync(2, TimeSpan.FromSeconds(2)));

        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_typing"));

        Assert.Equal(1, channel.StopCount);
        var startsAfterStop = channel.StartCount;
        await Task.Delay(80);
        Assert.Equal(startsAfterStop, channel.StartCount);
    }

    [Fact]
    public async Task ToolBoundary_MattermostWorkLane_SendsMidTextAsItsOwnMessage()
    {
        var lanes = new InMemoryLaneRepository();
        lanes.Seed(LaneRecord(Lane, Mode.Work, LaneChannel.Mattermost));
        var (router, sender, ledger) = Create(lanes);

        await router.PublishAsync(RpcEvents.TurnStarted, new TurnStartedEvent("trn_mid", Session, Lane, Target));
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_mid", Session, "先查一下 opencode 怎么起的、现在什么状态。"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_mid", Session, TurnToolPhases.Start, "shell", "查进程", Lane));
        // 工具收尾时缓冲里没有新正文：边界发一次就够，不能重复
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_mid", Session, TurnToolPhases.End, "shell", "查进程", Lane));
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_mid", Session, "已经恢复了，现在应该能远程上了。"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_mid"));

        // 中间正文与最后的正文分开两条，不再粘成一条
        Assert.Equal(
            ["先查一下 opencode 怎么起的、现在什么状态。", "已经恢复了，现在应该能远程上了。"],
            sender.Texts.Select(t => t.Text));
        Assert.All(sender.Texts, t => Assert.Equal(Target, t.Target));
        Assert.Equal(2, ledger.Rows.Count);
        Assert.All(ledger.Rows, r => Assert.Equal(Session, r.SessionId));
    }

    [Fact]
    public async Task ToolBoundary_NotAppliedWithoutLaneRepository()
    {
        // 没接 Lane 仓库 = 不启用边界先发，维持轮末整条发的老行为
        var (router, sender, _) = Create();

        await router.PublishAsync(RpcEvents.TurnStarted, new TurnStartedEvent("trn_off", Session, Lane, Target));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_off", Session, "中间正文"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_off", Session, TurnToolPhases.Start, "shell", "查", Lane));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_off", Session, "最后正文"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_off"));

        Assert.Equal("中间正文最后正文", Assert.Single(sender.Texts).Text);
    }

    [Fact]
    public async Task ToolBoundary_NotAppliedToRoleplayLane()
    {
        // RP 走轮末按空行拆的老规则，不启用工具边界先发
        var lanes = new InMemoryLaneRepository();
        lanes.Seed(LaneRecord("mattermost:roleplay", Mode.Roleplay, LaneChannel.Mattermost));
        var (router, sender, _) = Create(lanes, senderLane: "mattermost:roleplay");

        await router.PublishAsync(
            RpcEvents.TurnStarted,
            new TurnStartedEvent("trn_rp", Session, "mattermost:roleplay", Target));
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_rp", Session, "中间正文", "mattermost:roleplay"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_rp", Session, TurnToolPhases.Start, "image", "画图", "mattermost:roleplay"));
        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_rp", Session, "最后正文", "mattermost:roleplay"));
        await router.PublishAsync(
            RpcEvents.TurnCompleted,
            Completed("trn_rp", laneId: "mattermost:roleplay"));

        Assert.Equal("中间正文最后正文", Assert.Single(sender.Texts).Text);
    }

    [Fact]
    public async Task ToolBoundary_SkippedWithoutReplyTarget()
    {
        var lanes = new InMemoryLaneRepository();
        lanes.Seed(LaneRecord(Lane, Mode.Work, LaneChannel.Mattermost));
        var (router, sender, _) = Create(lanes);

        // 桌面发起的轮次没有回投地址：工具边界不发，轮末也不会发
        await router.PublishAsync(RpcEvents.TurnStarted, new TurnStartedEvent("trn_desk", "ses_desktop", Lane, null));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_desk", "ses_desktop", "中间正文"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_desk", "ses_desktop", TurnToolPhases.Start, "shell", "查", Lane));
        await router.PublishAsync(
            RpcEvents.TurnCompleted,
            Completed("trn_desk", sessionId: "ses_desktop", replyTarget: null));

        Assert.Empty(sender.Texts);
    }

    [Fact]
    public async Task ToolBoundary_HoldsBackPartialTag_SoInnerVoiceNeverLeaks()
    {
        var lanes = new InMemoryLaneRepository();
        lanes.Seed(LaneRecord(Lane, Mode.Work, LaneChannel.Mattermost));
        var (router, sender, _) = Create(lanes);

        await router.PublishAsync(RpcEvents.TurnStarted, new TurnStartedEvent("trn_tag", Session, Lane, Target));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_tag", Session, "前半<Inner"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_tag", Session, TurnToolPhases.Start, "shell", "查", Lane));
        Assert.Equal("前半", Assert.Single(sender.Texts).Text);

        await router.PublishAsync(
            RpcEvents.TurnDelta,
            new TurnDeltaEvent("trn_tag", Session, "Voice>自检</InnerVoice>后半"));
        await router.PublishAsync(RpcEvents.TurnCompleted, Completed("trn_tag"));

        // 已发的不重复，自检块不外漏，只剩没发过的尾部
        Assert.Equal(["前半", "后半"], sender.Texts.Select(t => t.Text));
    }

    [Fact]
    public async Task ToolBoundary_TextSentBeforeFailure_NotReSentWithNotice()
    {
        var lanes = new InMemoryLaneRepository();
        lanes.Seed(LaneRecord(Lane, Mode.Work, LaneChannel.Mattermost));
        var (router, sender, _) = Create(lanes);

        await router.PublishAsync(RpcEvents.TurnStarted, new TurnStartedEvent("trn_f", Session, Lane, Target));
        await router.PublishAsync(RpcEvents.TurnDelta, new TurnDeltaEvent("trn_f", Session, "中间正文"));
        await router.PublishAsync(
            RpcEvents.TurnTool,
            new TurnToolEvent("trn_f", Session, TurnToolPhases.Start, "shell", "查", Lane));
        await router.PublishAsync(
            RpcEvents.TurnFailed,
            new TurnFailedEvent("trn_f", Session, TurnFailureCodes.Cancelled, "已取消", Lane, Target));

        // 中间正文已经发过；失败只补通知，不把它和未发完的缓冲粘起来
        Assert.Equal(["中间正文", "（这一轮没跑完：已取消）"], sender.Texts.Select(t => t.Text));
    }

    private static (ChannelReplyRouter Router, RecordingSender Sender, InMemoryDeliveryRepository Ledger) Create(
        ILaneRepository? lanes = null,
        string senderLane = Lane)
    {
        var sender = new RecordingSender(senderLane);
        var ledger = new InMemoryDeliveryRepository();
        var delivery = new ReliableDelivery([sender], ledger, clock: new FixedClock(DateTimeOffset.UnixEpoch));
        var router = new ChannelReplyRouter(
            delivery,
            new TypingIndicator([], NullLogger<TypingIndicator>.Instance),
            NullLogger<ChannelReplyRouter>.Instance,
            lanes);
        return (router, sender, ledger);
    }

    private static LaneRecord LaneRecord(string id, Mode mode, LaneChannel channel) => new(
        id,
        channel,
        mode,
        ExternalKey: id,
        DisplayName: id,
        ActiveSessionId: null,
        LastInboundAt: null,
        LastInteractionAt: null,
        CreatedAt: DateTimeOffset.UnixEpoch);

    private static TurnCompletedEvent Completed(
        string turnId,
        string sessionId = Session,
        string? replyTarget = Target,
        IReadOnlyList<MessageAttachment>? attachments = null,
        string? laneId = Lane) => new(
        turnId,
        sessionId,
        MessageId: 1,
        new UsageSummary(1, 10, 20, 0, 10),
        laneId,
        replyTarget,
        attachments);
}
