using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Shoyee.Photo.Sdcli;

/// <summary>
/// sdcli 供应商：一次出图 = 起一个 <c>sdcli gen</c> 进程，输出到独立临时目录，读 PNG 字节后删目录。
///
/// 与 ComfyUI 供应商的差别：
/// <list type="bullet">
///   <item>没有常驻服务，每次都要重新载模型（本机实测整链约 215s）；</item>
///   <item>模型常驻 MPS 约 11G，所以用信号量保证**同一时刻只有一个进程**，
///     否则 RP 队列与工作模式 <c>image.render</c> 撞上就是两个 6.5G 权重；</item>
///   <item>每次用新的临时输出目录，避开 sdcli「同参数秒出」命中旧图。</item>
/// </list>
///
/// 流程与 <c>sdxl.json</c> 对齐：默认显式开 FaceDetailer / 换脸 / CodeFormer；
/// 负向词含 <c>face visible</c> 时走无脸分支（三个全关），与 Comfy 的 noface 工作流同义。
/// </summary>
public sealed class SdcliPhotoProvider : IPhotoProvider
{
    private readonly SdcliPhotoOptions _options;
    private readonly ILogger<SdcliPhotoProvider> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string? _executable;
    private readonly string? _configPath;
    private readonly string? _source;
    private readonly string _appDataRoot;

    /// <summary>创建供应商。</summary>
    /// <param name="options">配置。</param>
    /// <param name="workspaceRoot">工作区根（相对路径相对它解析）；空 = 相对当前目录。</param>
    /// <param name="appDataRoot">应用数据根（找智能体头像）；空 = <c>SHOYEE_HOME</c> 或系统默认位置。</param>
    /// <param name="logger">日志。</param>
    public SdcliPhotoProvider(
        SdcliPhotoOptions options,
        string? workspaceRoot = null,
        string? appDataRoot = null,
        ILogger<SdcliPhotoProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _logger = logger ?? NullLogger<SdcliPhotoProvider>.Instance;
        _executable = ResolvePath(options.Executable, workspaceRoot);
        _configPath = ResolvePath(options.ConfigPath, workspaceRoot);
        _source = ResolvePath(options.Source, workspaceRoot);
        _appDataRoot = ResolveAppDataRoot(appDataRoot);
    }

    /// <inheritdoc />
    public string Name => "sdcli";

    /// <inheritdoc />
    public bool Configured => _executable is not null && File.Exists(_executable);

    /// <inheritdoc />
    public async Task<PhotoResult> GenerateAsync(PhotoRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var executable = _executable;
        if (executable is null || !File.Exists(executable))
        {
            throw new InvalidOperationException(
                $"sdcli 入口不存在：{_options.Executable}（检查 photo.providers.sdcli.executable）。");
        }

        if (_configPath is not null && !File.Exists(_configPath))
        {
            throw new InvalidOperationException(
                $"sdcli 配置文件不存在：{_configPath}（检查 photo.providers.sdcli.configPath）。");
        }

        // 两个入口（RP 队列 / 工作模式 image.render）共用这一个 provider；串行等价于 Comfy 的服务端队列。
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var outDir = Path.Combine(
            Path.GetTempPath(),
            "shoyee-sdcli",
            Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(outDir);

            var arguments = BuildArguments(request, outDir);
            _logger.LogInformation(
                "sdcli 出图开始：{Width}x{Height}，seed {Seed}，换脸 {Swap}",
                request.Width,
                request.Height,
                request.Seed,
                arguments.Contains("--swap") ? "开" : "关");

            var (exitCode, stdout, stderr) = await RunAsync(executable, arguments, cancellationToken)
                .ConfigureAwait(false);

            if (exitCode != 0)
            {
                throw new InvalidOperationException(
                    $"sdcli 出图失败（退出码 {exitCode}）：{Tail(stderr.Length > 0 ? stderr : stdout)}");
            }

            var file = Directory
                .EnumerateFiles(outDir, "*.png")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (file is null)
            {
                throw new InvalidOperationException(
                    "sdcli 退出码 0 但没有输出 PNG：" + Tail(stderr.Length > 0 ? stderr : stdout));
            }

            var bytes = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "sdcli 出图完成：{FileName}（{Size} KB，seed {Seed}）",
                Path.GetFileName(file),
                bytes.Length / 1024,
                request.Seed);

            return new PhotoResult([new PhotoImage("image/png", bytes)]);
        }
        finally
        {
            TryDeleteDirectory(outDir);
            _gate.Release();
        }
    }

    /// <summary>拼命令行（测试用；<c>--config</c> 必须在子命令之前）。</summary>
    /// <param name="request">请求。</param>
    /// <param name="outDir">输出目录。</param>
    internal List<string> BuildArguments(PhotoRequest request, string outDir)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(outDir);

        var arguments = new List<string>(24);
        if (_configPath is not null)
        {
            arguments.Add("--config");
            arguments.Add(_configPath);
        }

        arguments.Add("gen");
        arguments.Add("--prompt");
        arguments.Add(request.Positive);
        arguments.Add("--negative-prompt");
        arguments.Add(request.Negative);
        arguments.Add("--seed");
        arguments.Add(request.Seed.ToString(CultureInfo.InvariantCulture));
        arguments.Add("--width");
        arguments.Add(request.Width.ToString(CultureInfo.InvariantCulture));
        arguments.Add("--height");
        arguments.Add(request.Height.ToString(CultureInfo.InvariantCulture));
        if (_options.Steps is > 0)
        {
            arguments.Add("--steps");
            arguments.Add(_options.Steps.Value.ToString(CultureInfo.InvariantCulture));
        }

        arguments.Add("--out");
        arguments.Add(outDir);

        var noFace = request.Negative.Contains("face visible", StringComparison.OrdinalIgnoreCase);
        var isCharacter = !string.IsNullOrWhiteSpace(request.FileNamePrefix);
        var source = isCharacter ? ResolveSource() : null;

        if (noFace)
        {
            // 与 Comfy 的 sdxl_noface.json 同义：只跑主干，不做脸部和换脸。
            arguments.Add("--no-face");
            arguments.Add("--no-swap");
            arguments.Add("--no-restore");
        }
        else if (source is not null)
        {
            // 显式开全链，不依赖 sdcli 自己 models.toml 的 [workflow] 开关。
            arguments.Add("--face");
            arguments.Add("--swap");
            arguments.Add("--restore");
            arguments.Add("--source");
            arguments.Add(source);
        }
        else
        {
            if (isCharacter)
            {
                _logger.LogWarning(
                    "角色图没有换脸源：photo.providers.sdcli.source 为空，且应用数据里没找到智能体头像，本次只出图不换脸。");
            }

            arguments.Add("--face");
            arguments.Add("--no-swap");
            arguments.Add("--no-restore");
        }

        return arguments;
    }

    /// <summary>配置里的 source 优先；否则用桌面当前智能体头像（每次出图重新解析）。</summary>
    private string? ResolveSource() => _source ?? AvatarFaceSource.Resolve(_appDataRoot);

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(
        string executable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"无法启动 sdcli：{executable}");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        var timeoutSeconds = Math.Max(1, _options.TimeoutSeconds);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process);
            await DrainAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            throw new TimeoutException(
                $"sdcli 出图超时（{timeoutSeconds}s）：{Tail(stderrTask.Result)}");
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            await DrainAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            throw;
        }

        return (process.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    private static async Task DrainAsync(Task<string> stdout, Task<string> stderr)
    {
        // 进程被杀后流会关闭；这里只负责把缓冲读完，不让读取任务悬着。
        try
        {
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (NotSupportedException)
        {
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Tail(string text, int maxLength = 800)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= maxLength ? trimmed : "…" + trimmed[^maxLength..];
    }

    /// <summary>应用数据根：参数优先，其次 <c>SHOYEE_HOME</c>，最后系统默认位置。</summary>
    private static string ResolveAppDataRoot(string? appDataRoot)
    {
        if (!string.IsNullOrWhiteSpace(appDataRoot))
        {
            return Path.GetFullPath(appDataRoot);
        }

        var custom = Environment.GetEnvironmentVariable("SHOYEE_HOME");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return Path.GetFullPath(custom);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library",
            "Application Support",
            "Shoyee");
    }

    /// <summary>展开 <c>~</c>；相对路径按工作区根解析。</summary>
    private static string? ResolvePath(string? path, string? workspaceRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var value = path.Trim();
        if (value == "~")
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        if (value.StartsWith("~/", StringComparison.Ordinal))
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                value[2..]);
        }

        if (Path.IsPathRooted(value) || string.IsNullOrWhiteSpace(workspaceRoot))
        {
            return value;
        }

        return Path.Combine(workspaceRoot, value);
    }
}
