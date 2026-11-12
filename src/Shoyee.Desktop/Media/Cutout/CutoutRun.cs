namespace Shoyee.Desktop.Media.Cutout;

/// <summary>外部抠图进程的退出码与输出。</summary>
/// <param name="ExitCode">退出码；<c>2</c> 表示没识别到主体。</param>
/// <param name="StandardOutput">标准输出。</param>
/// <param name="StandardError">标准错误。</param>
internal readonly record struct CutoutRun(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>进程自己报的失败原因；错误流优先，空则用标准输出。</summary>
    public string Detail => string.IsNullOrWhiteSpace(StandardError) ? StandardOutput : StandardError;
}
