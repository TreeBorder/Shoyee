namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 用户自备的抠图脚本 / 可执行文件（<c>SHOYEE_CUTOUT_CLI</c>）。
///
/// 这是跨平台的逃生口：Windows / Linux 上原生没有等价能力，
/// 可以指向一个包了 ONNX / rembg 的脚本，契约见 <see cref="CutoutProcess"/>。
/// </summary>
public sealed class ScriptCutout : IPortraitCutout
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private readonly string _script;

    /// <summary>创建实现。</summary>
    /// <param name="script">脚本或可执行文件路径。</param>
    public ScriptCutout(string script) => _script = script;

    /// <inheritdoc />
    public async Task<string> CreateAsync(string source, CancellationToken cancellationToken = default)
    {
        var (input, temporaryInput) = await CutoutProcess.PrepareInputAsync(source, cancellationToken);
        var output = CutoutProcess.NewOutputPath("script");

        try
        {
            var (file, arguments) = CutoutProcess.ScriptCommand(_script, input, output);
            var run = await CutoutProcess.RunAsync(file, arguments, Timeout, cancellationToken);
            CutoutProcess.EnsureSucceeded(run, output, "SHOYEE_CUTOUT_CLI 脚本");
            return output;
        }
        catch
        {
            CutoutProcess.TryDelete(output);
            throw;
        }
        finally
        {
            // 只有下载到临时目录的副本才删；本地原图（含 ~ 展开 / file://）绝不能碰
            if (temporaryInput)
            {
                CutoutProcess.TryDelete(input);
            }
        }
    }
}
