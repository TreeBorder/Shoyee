using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Shoyee.Desktop.Theming;

/// <summary>
/// 角色立绘：读用户替换后的透明 PNG，没有或读不出来时回落随包默认立绘。
/// </summary>
public static class PortraitResources
{
    private const string DefaultAsset = "avares://Shoyee.Desktop/Assets/portrait.png";

    /// <summary>按路径解码立绘；路径为空 / 文件不存在 / 解码失败都回落默认立绘。</summary>
    /// <param name="path">用户立绘绝对路径。</param>
    public static Bitmap? Resolve(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                return new Bitmap(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 图片坏了就回落默认，不拦界面
            }
        }

        try
        {
            using var stream = AssetLoader.Open(new Uri(DefaultAsset));
            return new Bitmap(stream);
        }
        catch (Exception)
        {
            // 预览 / 测试环境没有 Avalonia 资源时保持空图，由使用方决定是否显示占位
            return null;
        }
    }
}
