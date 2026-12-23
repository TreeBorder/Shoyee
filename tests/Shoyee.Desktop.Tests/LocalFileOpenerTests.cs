using Shoyee.Desktop.ViewModels.Items;
using Xunit;

namespace Shoyee.Desktop.Tests;

/// <summary>打开 / 定位文件的可用性判断（不真正启动外部程序）。</summary>
public sealed class LocalFileOpenerTests
{
    [Fact]
    public void MissingPathsAreNeitherOpenableNorRevealable()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-missing-{Guid.NewGuid():N}.pdf");

        Assert.False(LocalFileOpener.CanOpen(path));
        Assert.False(LocalFileOpener.CanReveal(path));
        Assert.False(LocalFileOpener.Reveal(path));
    }

    [Fact]
    public void ScriptExtensionsStayRevealOnly()
    {
        Assert.True(LocalFileOpener.ShouldRevealOnly("/tmp/run.command"));
        Assert.True(LocalFileOpener.ShouldRevealOnly("/tmp/Installer.pkg"));
        Assert.False(LocalFileOpener.ShouldRevealOnly("/tmp/report.pdf"));
    }
}
