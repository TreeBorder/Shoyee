using System.Text;
using System.Text.RegularExpressions;

namespace Shoyee.Contracts.Text;

/// <summary>
/// RP 正文按「空行（双换行）」切段：一个空行 = 一条消息（气泡）。
///
/// <c>&lt;br/&gt;</c> 先换成换行，所以正文里单个 <c>&lt;br/&gt;</c> 仍是同一气泡内的换行，
/// 两个连续 <c>&lt;br/&gt;</c>（或空行）才分泡。**单换行不再分泡**——Markdown 表格、
/// 列表、代码段必须留在同一气泡里才渲染得出来。
/// 代码块内部不切；空行不产生空消息。
/// </summary>
public static partial class ReplySegments
{
    /// <summary>把一段 RP 正文切成要逐条发送的片段。</summary>
    /// <param name="text">清洗后的正文（通常已过 <see cref="MessageText.CleanReply"/>）。</param>
    /// <returns>非空片段；原文没有内容时返回空列表。</returns>
    public static IReadOnlyList<string> Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var normalized = BreakTag().Replace(text, "\n")
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');

        var segments = new List<string>();
        var current = new StringBuilder();
        var inFence = false;

        foreach (var line in normalized.Split('\n'))
        {
            var stripped = line.TrimStart();
            if (inFence)
            {
                Append(current, line);
                if (stripped.StartsWith("```", StringComparison.Ordinal))
                {
                    inFence = false;
                }

                continue;
            }

            if (stripped.StartsWith("```", StringComparison.Ordinal))
            {
                Append(current, line);
                inFence = true;
                continue;
            }

            // 空行才是分段点；单换行留在同一段里
            if (line.Trim().Length == 0)
            {
                Flush(current, segments);
                continue;
            }

            Append(current, line);
        }

        Flush(current, segments);
        return segments;
    }

    private static void Append(StringBuilder builder, string line)
    {
        if (builder.Length > 0)
        {
            builder.Append('\n');
        }

        builder.Append(line);
    }

    private static void Flush(StringBuilder builder, List<string> segments)
    {
        if (builder.Length == 0)
        {
            return;
        }

        var segment = builder.ToString().Trim();
        builder.Clear();
        if (segment.Length > 0)
        {
            segments.Add(segment);
        }
    }

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTag();
}
