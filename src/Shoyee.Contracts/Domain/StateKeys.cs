namespace Shoyee.Contracts.Domain;

/// <summary>通用状态表里由系统维护的键（不是角色可编辑的状态）。</summary>
public static class StateKeys
{
    /// <summary>
    /// 用户最后一条消息的时间（UTC ISO 8601）。
    /// 两种模式的用户轮次都写它，心跳用它算闲置时长。
    /// </summary>
    public const string LastUserMessageAt = "last_user_message_at";
}
