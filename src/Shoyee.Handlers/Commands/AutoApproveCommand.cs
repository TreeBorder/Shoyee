using Shoyee.Contracts.Abstractions;

namespace Shoyee.Handlers.Commands;

/// <summary>
/// <c>/autoapprove [on|off]</c>：当前会话的免审批模式开关（不带参数 = 切换）。
/// 只对这条会话有效：<c>/new</c> 换新会话后自动失效，daemon 重启也会清掉。
/// </summary>
public sealed class AutoApproveCommand : ICommandHandler
{
    private readonly IApprovalConsole _approvals;

    /// <summary>创建指令。</summary>
    /// <param name="approvals">审批台。</param>
    public AutoApproveCommand(IApprovalConsole approvals)
    {
        ArgumentNullException.ThrowIfNull(approvals);
        _approvals = approvals;
    }

    /// <inheritdoc />
    public string CommandName => "autoapprove";

    /// <inheritdoc />
    public string Description => "免审批模式开关（仅本会话，on/off，不带参数=切换）";

    /// <inheritdoc />
    public Task<string> HandleAsync(CommandContext context, CancellationToken cancellationToken = default)
    {
        var argument = context.Arguments.Trim().ToLowerInvariant();
        bool? requested = argument switch
        {
            "" => !_approvals.IsAutoApprove(context.TargetId),
            "on" or "true" or "1" => true,
            "off" or "false" or "0" => false,
            _ => null,
        };
        if (requested is null)
        {
            return Task.FromResult("🙅 用法：/autoapprove [on|off]（不带参数切换）");
        }

        var enabled = _approvals.SetAutoApprove(context.TargetId, requested.Value);
        return Task.FromResult(enabled
            ? "🔓 免审批模式已开启：本会话接下来的工具调用不再弹审批（/autoapprove off 恢复）。"
            : "🔒 免审批模式已关闭：恢复审批。");
    }
}
