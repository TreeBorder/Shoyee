namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// macOS 原生抠图：调用随包的 <c>shoyee-cutout</c>（Vision 的
/// <c>VNGenerateForegroundInstanceMaskRequest</c>，也就是「移除背景」用的同一个引擎）。
///
/// 相比 photocraft：实拍/杂乱背景的主体判断更稳、发丝边缘更干净，且不依赖用户装任何东西。
/// 源文件见 <c>src/Shoyee.Menu/Cutout/main.swift</c>，由 <c>build-app.sh</c> 编进 bundle。
/// </summary>
public sealed class MacVisionCutout : IPortraitCutout
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    private readonly string _helper;

    /// <summary>创建实现。</summary>
    /// <param name="helper">可执行文件路径。</param>
    public MacVisionCutout(string helper) => _helper = helper;

    /// <summary>是否可用：只在 macOS，且包里有 helper。</summary>
    public static bool IsAvailable(string helper)
        => OperatingSystem.IsMacOS() && CutoutProcess.IsFile(helper);

    /// <inheritdoc />
    public async Task<string> CreateAsync(string source, CancellationToken cancellationToken = default)
    {
        var (input, temporaryInput) = await CutoutProcess.PrepareInputAsync(source, cancellationToken);
        var output = CutoutProcess.NewOutputPath("vision");

        try
        {
            var run = await CutoutProcess.RunAsync(
                _helper, [input, output], Timeout, cancellationToken);
            CutoutProcess.EnsureSucceeded(run, output, "macOS 原生");
            return output;
        }
        catch
        {
            CutoutProcess.TryDelete(output);
            throw;
        }
        finally
        {
            if (temporaryInput)
            {
                // 只有下载到临时目录的副本才删；本地原图（含 ~ 展开 / file://）绝不能碰
                CutoutProcess.TryDelete(input);
            }
        }
    }
}
