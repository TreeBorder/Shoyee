using System.Diagnostics;
using System.Net.Http;

namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 抠图实现的公共部分：取输入副本、起外部进程、统一退出码语义、回收临时文件。
///
/// 进程契约（macOS 的 <c>shoyee-cutout</c>、<c>photocraft-cli</c>、用户脚本都遵守）：
/// <c>程序 &lt;输入图&gt; &lt;输出png&gt;</c>，退出码 0 成功 / 2 没识别出主体 / 其它失败，
/// 输出必须是**与原图同尺寸**的 RGBA PNG（立绘的水平偏移依赖画布不变，不能按主体裁边）。
/// </summary>
internal static class CutoutProcess
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>准备输入：下载 http(s) 图或展开本地路径，返回路径与「是否为临时副本」。</summary>
    internal static async Task<(string Path, bool Temporary)> PrepareInputAsync(
        string source, CancellationToken cancellationToken)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "http" or "https")
            {
                var bytes = await Http.GetByteArrayAsync(uri, cancellationToken);
                var extension = Path.GetExtension(uri.AbsolutePath);
                if (extension.Length is < 2 or > 6)
                {
                    extension = ".png";
                }

                var downloaded = Path.Combine(
                    Path.GetTempPath(), $"shoyee-portrait-src-{Guid.NewGuid():N}{extension}");
                await File.WriteAllBytesAsync(downloaded, bytes, cancellationToken);
                return (downloaded, true);
            }

            if (uri.Scheme == "file")
            {
                source = uri.LocalPath;
            }
        }

        var path = Expand(source);
        if (!IsFile(path))
        {
            throw new FileNotFoundException("源图不存在或已被移动。", path);
        }

        return (path, false);
    }

    /// <summary>给输出 PNG 起一个临时文件名；调用方负责删除。</summary>
    internal static string NewOutputPath(string backend)
        => Path.Combine(Path.GetTempPath(), $"shoyee-portrait-{backend}-{Guid.NewGuid():N}.png");

    /// <summary>跑一个外部抠图进程。</summary>
    /// <exception cref="InvalidOperationException">进程起不来。</exception>
    /// <exception cref="TimeoutException">超过 <paramref name="timeout"/>。</exception>
    internal static async Task<CutoutRun> RunAsync(
        string file, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"{Path.GetFileName(file)} 启动失败。");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw new TimeoutException($"抠图超时（超过 {timeout.TotalMinutes:0} 分钟）。");
        }

        return new CutoutRun(process.ExitCode, await stdout, await stderr);
    }

    /// <summary>按进程契约解释结果：退出码 2 = 没主体，其它非 0 = 失败，0 但没文件也算失败。</summary>
    internal static void EnsureSucceeded(CutoutRun run, string output, string backend)
    {
        if (run.ExitCode == 2)
        {
            throw new NoSubjectException();
        }

        if (run.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"{backend}：抠图失败（退出码 {run.ExitCode}）：{Clip(run.Detail)}");
        }

        if (!IsFile(output))
        {
            throw new InvalidOperationException($"{backend}：没有输出 PNG。");
        }
    }

    /// <summary>把脚本路径和参数套成可执行命令；.ps1 / .bat 换成对应解释器。</summary>
    internal static (string FileName, string[] Arguments) ScriptCommand(
        string script, params string[] arguments)
        => Path.GetExtension(script).ToLowerInvariant() switch
        {
            ".ps1" => ("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, .. arguments]),
            ".bat" or ".cmd" => ("cmd", ["/c", script, .. arguments]),
            _ => (script, arguments),
        };

    /// <summary>展开 <c>~</c>。</summary>
    internal static string Expand(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        path = path.Trim();
        return path.StartsWith('~')
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                path[1..].TrimStart('/'))
            : path;
    }

    internal static bool IsFile(string path)
        => !string.IsNullOrWhiteSpace(path) && File.Exists(path);

    internal static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时文件删不掉不影响主流程
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // 进程已经退出（或平台不支持 kill），忽略
        }
    }

    private static string Clip(string text)
    {
        text = text.Trim();
        return text.Length <= 300 ? text : text[..300] + "…";
    }
}
