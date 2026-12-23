using System.Text.Json;
using Shoyee.Contracts.Domain;

namespace Shoyee.Contracts.Dtos;

/// <summary>审批请求（事件 <c>approval.request</c> 与 <c>approvals</c> 表共用）。</summary>
/// <param name="ApprovalId">审批 id。</param>
/// <param name="SessionId">所属会话；RP 用 Lane id 占位（RP 没有会话）。</param>
/// <param name="TurnId">所属轮次。</param>
/// <param name="ToolName">工具名。</param>
/// <param name="Command">命令裸原文（非命令类工具为 null，展示用）。</param>
/// <param name="Arguments">完整参数（<c>command</c> 字段同样是原文，不转义）。</param>
/// <param name="CreatedAt">发起时间（UTC）。</param>
/// <param name="ExpiresAt">超时时间（UTC），过期按拒绝处理。</param>
/// <param name="LaneId">所属 Lane（可见性过滤用）。</param>
/// <param name="ReplyTarget">
/// 本轮回投到 IM 的地址；桌面发起的轮次为 null。IM 旁路只对它非空且有地址的轮次发提示，
/// 不能拿会话所属 Lane 的 <c>last_target</c> 兜底——否则桌面继续 Mattermost 会话时，
/// 审批提示会跑到 Mattermost。
/// </param>
public sealed record ApprovalRequestDto(
    string ApprovalId,
    string SessionId,
    string TurnId,
    string ToolName,
    string? Command,
    JsonElement? Arguments,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    string? LaneId = null,
    string? ReplyTarget = null);

/// <summary>审批结论事件。</summary>
/// <param name="ApprovalId">审批 id。</param>
/// <param name="Decision">结论。</param>
/// <param name="DecidedAt">时间（UTC）。</param>
/// <param name="SessionId">所属会话；RP 用 Lane id 占位。</param>
/// <param name="LaneId">所属 Lane。</param>
/// <param name="ReplyTarget">本轮回投到 IM 的地址；桌面发起的轮次为 null（批完不再恢复 IM typing）。</param>
public sealed record ApprovalResolvedDto(
    string ApprovalId,
    ApprovalDecision Decision,
    DateTimeOffset DecidedAt,
    string? SessionId = null,
    string? LaneId = null,
    string? ReplyTarget = null);
