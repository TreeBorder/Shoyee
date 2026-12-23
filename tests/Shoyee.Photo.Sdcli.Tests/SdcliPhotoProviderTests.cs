using Xunit;

namespace Shoyee.Photo.Sdcli.Tests;

/// <summary>sdcli 供应商：用假入口脚本验证参数、输出读取与错误路径，不跑真模型。</summary>
public sealed class SdcliPhotoProviderTests
{
    [Fact]
    public async Task Generate_PassesRequestAndReturnsPng()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var config = WriteFile(root, "models.toml", string.Empty);
            var source = WriteFile(root, "border.jpg", "face");

            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, config, source, TimeoutSeconds: 30),
                root,
                root);

            var result = await provider.GenerateAsync(new PhotoRequest(
                "a, b",
                "bad",
                832,
                1216,
                42,
                "border"));

            var image = Assert.Single(result.Images);
            Assert.Equal("image/png", image.Mime);
            Assert.Equal("fake-png"u8.ToArray(), image.Data);

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Equal("--config", arguments[0]);
            Assert.Equal(config, arguments[1]);
            Assert.Equal("gen", arguments[2]);
            Assert.Equal("a, b", ValueOf(arguments, "--prompt"));
            Assert.Equal("bad", ValueOf(arguments, "--negative-prompt"));
            Assert.Equal("42", ValueOf(arguments, "--seed"));
            Assert.Equal("832", ValueOf(arguments, "--width"));
            Assert.Equal("1216", ValueOf(arguments, "--height"));
            Assert.Equal(source, ValueOf(arguments, "--source"));
            Assert.Contains("--face", arguments);
            Assert.Contains("--swap", arguments);
            Assert.Contains("--restore", arguments);
            Assert.Contains("--out", arguments);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_FaceVisible_DisablesAllPostProcessing()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var source = WriteFile(root, "border.jpg", "face");
            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, Source: source, TimeoutSeconds: 30),
                root,
                root);

            await provider.GenerateAsync(new PhotoRequest("x", "face visible", 832, 1216, 1, "border"));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Contains("--no-face", arguments);
            Assert.Contains("--no-swap", arguments);
            Assert.Contains("--no-restore", arguments);
            Assert.DoesNotContain("--source", arguments);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_GenericImage_DoesNotSwapEvenWithSource()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var source = WriteFile(root, "border.jpg", "face");
            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, Source: source, TimeoutSeconds: 30),
                root,
                root);

            // 工作模式不传 FileNamePrefix：通用生图不换脸。
            await provider.GenerateAsync(new PhotoRequest("x", string.Empty, 832, 1216, 1));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Contains("--face", arguments);
            Assert.Contains("--no-swap", arguments);
            Assert.Contains("--no-restore", arguments);
            Assert.DoesNotContain("--source", arguments);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_NonZeroExit_IncludesStderr()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, "#!/bin/sh\necho 'boom' >&2\nexit 3\n");
            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, TimeoutSeconds: 30),
                root,
                root);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.GenerateAsync(new PhotoRequest("x", string.Empty, 1, 1, 1)));

            Assert.Contains("退出码 3", error.Message);
            Assert.Contains("boom", error.Message);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_Timeout_ThrowsTimeout()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, "#!/bin/sh\nsleep 10\n");
            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, TimeoutSeconds: 1),
                root,
                root);

            await Assert.ThrowsAsync<TimeoutException>(
                () => provider.GenerateAsync(new PhotoRequest("x", string.Empty, 1, 1, 1)));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_NoConfiguredSource_UsesDesktopAgentAvatar()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var appData = Path.Combine(root, "appdata");
            Directory.CreateDirectory(appData);
            var avatar = WriteFile(appData, "agent-face.jpg", "face");
            File.WriteAllText(
                Path.Combine(appData, "desktop.json"),
                System.Text.Json.JsonSerializer.Serialize(new { AgentAvatarPath = avatar }));

            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, TimeoutSeconds: 30),
                root,
                appData);

            await provider.GenerateAsync(new PhotoRequest("x", string.Empty, 832, 1216, 1, "border"));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Equal(avatar, ValueOf(arguments, "--source"));
            Assert.Contains("--swap", arguments);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_NoConfiguredSource_FindsAvatarInAppDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var appData = Path.Combine(root, "appdata");
            var avatars = Path.Combine(appData, "avatars");
            Directory.CreateDirectory(avatars);
            var avatar = WriteFile(avatars, "agent.png", "face");

            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, TimeoutSeconds: 30),
                root,
                appData);

            await provider.GenerateAsync(new PhotoRequest("x", string.Empty, 832, 1216, 1, "border"));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Equal(avatar, ValueOf(arguments, "--source"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_ConfiguredSource_WinsOverAvatar()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var appData = Path.Combine(root, "appdata");
            var avatars = Path.Combine(appData, "avatars");
            Directory.CreateDirectory(avatars);
            WriteFile(avatars, "agent.png", "avatar-face");
            var configured = WriteFile(root, "chosen-face.jpg", "chosen");

            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, Source: configured, TimeoutSeconds: 30),
                root,
                appData);

            await provider.GenerateAsync(new PhotoRequest("x", string.Empty, 832, 1216, 1, "border"));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Equal(configured, ValueOf(arguments, "--source"));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Generate_NoSourceAndNoAvatar_DoesNotSwap()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = NewRoot();
        try
        {
            var executable = WriteScript(root, SuccessScript);
            var appData = Path.Combine(root, "appdata");
            Directory.CreateDirectory(appData);

            var provider = new SdcliPhotoProvider(
                new SdcliPhotoOptions(executable, TimeoutSeconds: 30),
                root,
                appData);

            await provider.GenerateAsync(new PhotoRequest("x", string.Empty, 832, 1216, 1, "border"));

            var arguments = File.ReadAllLines(Path.Combine(root, "args.txt"));
            Assert.Contains("--no-swap", arguments);
            Assert.DoesNotContain("--source", arguments);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Configured_MissingExecutable_IsFalse()
    {
        var provider = new SdcliPhotoProvider(
            new SdcliPhotoOptions(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing")));

        Assert.False(provider.Configured);
    }

    private const string SuccessScript = """
        #!/bin/sh
        d=$(dirname "$0")
        printf '%s\n' "$@" > "$d/args.txt"
        out=""
        while [ "$#" -gt 0 ]; do
          if [ "$1" = "--out" ]; then out="$2"; fi
          shift
        done
        mkdir -p "$out"
        printf 'fake-png' > "$out/result.png"
        exit 0
        """;

    private static string? ValueOf(IReadOnlyList<string> arguments, string name)
    {
        for (var i = 0; i < arguments.Count - 1; i++)
        {
            if (string.Equals(arguments[i], name, StringComparison.Ordinal))
            {
                return arguments[i + 1];
            }
        }

        return null;
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "shoyee-sdcli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string WriteScript(string root, string body)
    {
        var path = Path.Combine(root, "sdcli-fake");
        File.WriteAllText(path, body.ReplaceLineEndings("\n"));
        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static string WriteFile(string root, string name, string content)
    {
        var path = Path.Combine(root, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
