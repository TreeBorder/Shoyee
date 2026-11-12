using Shoyee.Contracts.Text;
using Xunit;

namespace Shoyee.Channels.Tests.Delivery;

/// <summary>RP 正文按空行（双换行）切段，单换行保留，代码块不拆。</summary>
public sealed class ReplySegmentsTests
{
    [Fact]
    public void SplitsOnBlankLines_AndBreakTagsBecomeNewlines()
    {
        var segments = ReplySegments.Split("第一段\n第二段<br/>第三段\n\n第四段");

        Assert.Equal(["第一段\n第二段\n第三段", "第四段"], segments);
    }

    [Fact]
    public void ConsecutiveBreakTags_SplitBubbles()
    {
        var segments = ReplySegments.Split("第一段<br/><br/>第二段");

        Assert.Equal(["第一段", "第二段"], segments);
    }

    [Fact]
    public void KeepsTableAndCodeFenceTogether()
    {
        var segments = ReplySegments.Split(
            "| 列 | 值 |\n| --- | --- |\n| a | 1 |\n\n看代码：\n\n```csharp\nvar a = 1;\n\nvar b = 2;\n```\n\n结束");

        Assert.Equal(
            [
                "| 列 | 值 |\n| --- | --- |\n| a | 1 |",
                "看代码：",
                "```csharp\nvar a = 1;\n\nvar b = 2;\n```",
                "结束",
            ],
            segments);
    }

    [Fact]
    public void IgnoresEmptyLines()
    {
        Assert.Equal(["在"], ReplySegments.Split("\n\n在\n\n"));
        Assert.Empty(ReplySegments.Split("  \n\t\n"));
    }
}
