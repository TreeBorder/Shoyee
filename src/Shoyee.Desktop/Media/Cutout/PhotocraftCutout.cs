namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 兜底实现：调用本机 <c>photocraft-cli</c> 的 <c>layer.removeBackground</c>。
///
/// 干净纯色背景可用；实拍感背景的主体判断会错、<c>refine</c> 开关无差别
/// （见 <c>notes/踩坑/媒体与检索.md</c>）。没有原生 helper 的平台可以装它顶着。
/// </summary>
public sealed class PhotocraftCutout : IPortraitCutout
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private static readonly string[] CandidatePaths =
    [
        "~/Tools/artcraft/photocraft/photocraft-cli",
        "/opt/homebrew/bin/photocraft-cli",
        "/usr/local/bin/photocraft-cli",
    ];

    private readonly string _cli;

    /// <summary>创建实现。</summary>
    /// <param name="cli"><c>photocraft-cli</c> 路径。</param>
    public PhotocraftCutout(string cli) => _cli = cli;

    /// <summary>定位 <c>photocraft-cli</c>：本机安装目录优先，其次 PATH；找不到返回 null。</summary>
    public static string? Find()
    {
        foreach (var candidate in CandidatePaths)
        {
            var path = CutoutProcess.Expand(candidate);
            if (CutoutProcess.IsFile(path))
            {
                return path;
            }
        }

        var searchPath = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in searchPath.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var path = Path.Combine(directory, "photocraft-cli");
            if (CutoutProcess.IsFile(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<string> CreateAsync(string source, CancellationToken cancellationToken = default)
    {
        var (input, temporaryInput) = await CutoutProcess.PrepareInputAsync(source, cancellationToken);
        var output = CutoutProcess.NewOutputPath("photocraft");

        try
        {
            var run = await CutoutProcess.RunAsync(
                _cli,
                [
                    "run", input,
                    "--cmd", "layer.removeBackground",
                    "--params", """{"refine":true}""",
                    "--out", output,
                ],
                Timeout,
                cancellationToken);
            CutoutProcess.EnsureSucceeded(run, output, "photocraft-cli");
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
