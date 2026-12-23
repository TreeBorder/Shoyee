using System.Globalization;

namespace Shoyee.Contracts.Text;

/// <summary>
/// 消息时间标签：把真实发送时间写进 user 消息正文，模型才知道「刚才」是哪天。
///
/// 这是 RP 一直在用的做法（<c>&lt;Time&gt;[消息时间: …]&lt;/Time&gt;</c>）。
/// 工作模式同样用它，而不是 DeepSeek 的 <c>latest_reminder</c> 角色：
/// Microsoft.Extensions.AI 的 OpenAI 适配器会丢掉未知角色，写进正文则能随历史原样回传，
/// prompt cache 的前缀也保持稳定。
/// </summary>
public static class MessageTimeTag
{
    /// <summary>按本地时间生成标签前缀。</summary>
    /// <param name="at">消息发送时间（带时区）。</param>
    public static string Format(DateTimeOffset at)
        => $"<Time>[消息时间: {at.ToString("yyyy-MM-dd(ddd) HH:mm zzz", CultureInfo.CurrentCulture)}]</Time>";

    /// <summary>把时间标签拼到正文前面。</summary>
    /// <param name="text">原始正文。</param>
    /// <param name="at">消息发送时间（带时区）。</param>
    public static string Prepend(string text, DateTimeOffset at)
        => Format(at) + text;
}
