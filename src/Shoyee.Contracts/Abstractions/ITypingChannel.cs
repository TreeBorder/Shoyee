namespace Shoyee.Contracts.Abstractions;

/// <summary>
/// 可选的 typing 能力：适配器按渠道支持情况实现，管线用它显示「正在输入」。
///
/// 调用约定：轮次开始发 <see cref="SendTypingAsync"/>，之后由 <c>TypingIndicator</c>
/// 按渠道过期节奏反复刷新（Mattermost 约 5s 就过期），轮次结束/挂起审批时发
/// <see cref="StopTypingAsync"/>(自动过期的渠道实现成空操作即可)。
/// </summary>
public interface ITypingChannel
{
    /// <summary>开始 typing。</summary>
    /// <param name="target">回投地址（<see cref="Dtos.InboundMessage.Target"/>）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task SendTypingAsync(string target, CancellationToken cancellationToken = default);

    /// <summary>停止 typing（渠道自动过期时可为空操作）。</summary>
    /// <param name="target">回投地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task StopTypingAsync(string target, CancellationToken cancellationToken = default);
}
