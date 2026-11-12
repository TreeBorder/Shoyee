namespace Shoyee.Desktop.Media.Cutout;

/// <summary>没有可用的抠图实现：保留在组合根，让按钮能在点击时给出可操作的提示，而不是启动即崩。</summary>
public sealed class UnavailableCutout : IPortraitCutout
{
    private readonly string _reason;

    /// <summary>创建实现。</summary>
    /// <param name="reason">为什么没有可用实现。</param>
    public UnavailableCutout(string reason) => _reason = reason;

    /// <inheritdoc />
    public Task<string> CreateAsync(string source, CancellationToken cancellationToken = default)
        => throw new InvalidOperationException(_reason);
}
