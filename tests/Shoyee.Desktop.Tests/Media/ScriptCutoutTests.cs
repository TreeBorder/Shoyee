using Shoyee.Desktop.Media.Cutout;
using Xunit;

namespace Shoyee.Desktop.Tests.Media;

/// <summary>
/// 外部脚本契约：<c>脚本 &lt;输入&gt; &lt;输出&gt;</c>，退出码 0 / 2 / 其它。
/// 这条契约是 Windows / Linux 接入的前提，改之前先看 <see cref="CutoutProcess"/> 的注释。
/// </summary>
public sealed class ScriptCutoutTests
{
    [Fact]
    public async Task RunsScriptAndReturnsOutputPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // 契约本身跨平台，但这里用 sh 脚本验证；Windows 上跑不了
        }

        using var workspace = new ScriptWorkspace("cp \"$1\" \"$2\"", exitCode: 0);

        var output = await workspace.Cutout.CreateAsync(workspace.Input);

        Assert.True(File.Exists(output));
        Assert.Equal(await File.ReadAllBytesAsync(workspace.Input), await File.ReadAllBytesAsync(output));
        File.Delete(output);
    }

    [Fact]
    public async Task NoSubjectExitCodeBecomesTypedException()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new ScriptWorkspace("echo nope >&2; exit 2", exitCode: 2);

        await Assert.ThrowsAsync<NoSubjectException>(
            () => workspace.Cutout.CreateAsync(workspace.Input));
    }

    [Fact]
    public async Task FailureCarriesExitCodeAndMessage()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new ScriptWorkspace("echo 模型缺失 >&2; exit 3", exitCode: 3);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workspace.Cutout.CreateAsync(workspace.Input));

        Assert.Contains("退出码 3", error.Message, StringComparison.Ordinal);
        Assert.Contains("模型缺失", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingSourceFailsBeforeRunningScript()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var workspace = new ScriptWorkspace("cp \"$1\" \"$2\"", exitCode: 0);

        await Assert.ThrowsAsync<FileNotFoundException>(
            () => workspace.Cutout.CreateAsync(Path.Combine(workspace.Root, "没有这张图.png")));
    }

    /// <summary>临时目录 + 一个 shell 脚本入口。</summary>
    private sealed class ScriptWorkspace : IDisposable
    {
        public ScriptWorkspace(string body, int exitCode)
        {
            Root = Path.Combine(Path.GetTempPath(), $"shoyee-cutout-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);

            Input = Path.Combine(Root, "input.png");
            File.WriteAllBytes(Input, [0x89, 0x50, 0x4E, 0x47]);

            var script = Path.Combine(Root, "cut.sh");
            File.WriteAllText(script, $"#!/bin/sh\n{body}\nexit {exitCode}\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    script,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            Cutout = new ScriptCutout(script);
        }

        public string Root { get; }

        public string Input { get; }

        public ScriptCutout Cutout { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 临时目录删不掉不影响断言结果
            }
        }
    }
}
