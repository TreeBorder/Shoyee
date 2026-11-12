namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 抠图实现的唯一选择点（组合根调用）。
///
/// 优先级：<c>SHOYEE_CUTOUT_CLI</c> 指定脚本 → macOS 随包 helper → photocraft-cli。
/// 平台判断只在这里出现，各实现内部不感知平台，换平台只需加一个实现。
/// </summary>
public static class CutoutFactory
{
    /// <summary>随包原生抠图工具的文件名（与 <c>build-app.sh</c> 一致）。</summary>
    public const string NativeHelperName = "shoyee-cutout";

    /// <summary>指向自定义抠图脚本 / 可执行文件的环境变量。</summary>
    public const string ScriptVariable = "SHOYEE_CUTOUT_CLI";

    /// <summary>随包 helper 的路径：桌面端安装后就在同一目录（<c>Contents/MacOS</c>）。</summary>
    public static string NativeHelperPath
        => Path.Combine(AppContext.BaseDirectory, NativeHelperName);

    /// <summary>按平台与可用性挑一个实现；一个都没有时返回只负责报错的实现。</summary>
    public static IPortraitCutout Create()
    {
        var script = CutoutProcess.Expand(Environment.GetEnvironmentVariable(ScriptVariable));
        if (CutoutProcess.IsFile(script))
        {
            return new ScriptCutout(script);
        }

        var helper = NativeHelperPath;
        if (MacVisionCutout.IsAvailable(helper))
        {
            return new MacVisionCutout(helper);
        }

        if (PhotocraftCutout.Find() is { } cli)
        {
            return new PhotocraftCutout(cli);
        }

        return new UnavailableCutout(
            "没有可用的抠图实现：macOS 安装包应自带 shoyee-cutout；开发目录或其它平台"
            + "可以装 photocraft-cli（brew install photocraft-cli），"
            + $"或用 {ScriptVariable} 指定一个脚本。");
    }
}
