using Avalonia;
using Avalonia.Headless;
using Shoyee.Desktop;
using Shoyee.Desktop.Theming;
using Shoyee.Desktop.ViewModels;
using Xunit;

namespace Shoyee.Desktop.Tests;

/// <summary>
/// desktop.json 的启动装载与工作 / 角色两套显示开关。
///
/// 回归点：构造 <see cref="MainViewModel"/> 时会逐个属性灌入持久化设置；
/// 守卫如果没从第一行就打开，前几行赋值会把「还没填上立绘路径」的半成品写回磁盘。
/// </summary>
[Collection("Avalonia")]
public sealed class DesktopSettingsPersistenceTests
{
    public DesktopSettingsPersistenceTests()
    {
        if (Application.Current is null)
        {
            AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia()
                .SetupWithoutStarting();
        }
    }

    [Fact]
    public void StartupDoesNotClobberPortraitOrScale()
    {
        WithTempHome(directory =>
        {
            var service = new AppearanceService(directory);
            service.Save(new AppearanceSettings(
                ThemeMode.Light,
                AccentColor.Teal,
                DisplayName: "小义",
                Tagline: "测试用",
                WorkspacePath: "/tmp/shoyee",
                SidebarCollapsed: true,
                PortraitScale: 1.2,
                PortraitPath: "/tmp/portraits/portrait.png"));

            var viewModel = new MainViewModel(service);

            Assert.Equal("/tmp/portraits/portrait.png", viewModel.Roleplay.PortraitPath);
            Assert.Equal(1.2, viewModel.Roleplay.PortraitScale);

            var saved = service.Load();
            Assert.Equal("/tmp/portraits/portrait.png", saved.PortraitPath);
            Assert.Equal(1.2, saved.PortraitScale);
        });
    }

    [Fact]
    public void AdoptsStoredPortraitWhenJsonLostPathAndResetDeletesIt()
    {
        WithTempHome(directory =>
        {
            var portraitDirectory = Path.Combine(directory, "portraits");
            Directory.CreateDirectory(portraitDirectory);
            var stored = Path.Combine(portraitDirectory, "portrait.png");
            File.WriteAllBytes(stored, [1, 2, 3]);

            var service = new AppearanceService(directory);
            service.Save(new AppearanceSettings(SettingsVersion: AppearanceService.CurrentSettingsVersion));

            var viewModel = new MainViewModel(service);
            Assert.Equal(stored, viewModel.Roleplay.PortraitPath);
            Assert.True(viewModel.HasCustomPortrait);

            viewModel.ResetPortraitCommand.Execute(null);
            Assert.Null(viewModel.Roleplay.PortraitPath);
            Assert.False(File.Exists(stored));
        });
    }

    [Fact]
    public void WorkAndRoleplayToolReasoningAreIndependent()
    {
        WithTempHome(directory =>
        {
            var service = new AppearanceService(directory);
            var viewModel = new MainViewModel(service);

            Assert.True(viewModel.Work.ShowToolCalls);
            Assert.True(viewModel.Work.ShowReasoning);
            Assert.False(viewModel.Roleplay.ShowToolCalls);
            Assert.False(viewModel.Roleplay.ShowReasoning);

            viewModel.Work.ShowToolCalls = false;

            Assert.False(viewModel.Work.ShowToolCalls);
            Assert.False(viewModel.Roleplay.ShowReasoning);
            Assert.False(viewModel.Roleplay.ShowToolCalls);

            viewModel.Roleplay.ShowReasoning = true;

            Assert.True(viewModel.Roleplay.ShowReasoning);
            Assert.False(viewModel.Work.ShowToolCalls);
            Assert.True(viewModel.Work.ShowReasoning);

            var saved = service.Load();
            Assert.False(saved.ShowToolCalls);
            Assert.True(saved.ShowReasoning);
            Assert.False(saved.RoleplayShowToolCalls);
            Assert.True(saved.RoleplayShowReasoning);
        });
    }

    [Fact]
    public void LegacySharedDisplayFlagsMigrateToNewDefaults()
    {
        WithTempHome(directory =>
        {
            // 旧文件：没有 Roleplay* 字段、版本 3，工具关、思考开。
            File.WriteAllText(
                Path.Combine(directory, "desktop.json"),
                """
                {
                  "ShowToolCalls": false,
                  "ShowReasoning": true,
                  "SettingsVersion": 3
                }
                """);

            var loaded = new AppearanceService(directory).Load();
            Assert.True(loaded.ShowToolCalls);
            Assert.True(loaded.ShowReasoning);
            Assert.False(loaded.RoleplayShowToolCalls);
            Assert.False(loaded.RoleplayShowReasoning);
        });
    }

    private static void WithTempHome(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"shoyee-desktop-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var oldHome = Environment.GetEnvironmentVariable("SHOYEE_HOME");
        Environment.SetEnvironmentVariable("SHOYEE_HOME", directory);
        try
        {
            action(directory);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SHOYEE_HOME", oldHome);
            Directory.Delete(directory, recursive: true);
        }
    }
}
