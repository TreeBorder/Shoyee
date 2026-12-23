using System.Text.Json;

namespace Shoyee.Photo.Sdcli;

/// <summary>
/// 换脸源图回落：配置没写 <c>source</c> 时用桌面的**智能体头像**。
///
/// 优先读 <c>{appDataRoot}/desktop.json</c> 的 <c>AgentAvatarPath</c>（桌面换头像会更新它），
/// 读不到再扫 <c>{appDataRoot}/avatars/agent.*</c>（桌面导入时按 <c>agent.扩展名</c> 落盘）。
/// 每次出图都重新解析，所以桌面换头像后不必重启 daemon。
/// </summary>
internal static class AvatarFaceSource
{
    private static readonly string[] AvatarExtensions = ["jpg", "jpeg", "png", "webp"];

    /// <summary>解析当前头像文件；没有头像返回 null。</summary>
    /// <param name="appDataRoot">应用数据根目录（<c>~/Library/Application Support/Shoyee</c>）。</param>
    public static string? Resolve(string appDataRoot)
    {
        if (string.IsNullOrWhiteSpace(appDataRoot))
        {
            return null;
        }

        var fromDesktop = ReadDesktopAvatarPath(appDataRoot);
        if (fromDesktop is not null && File.Exists(fromDesktop))
        {
            return fromDesktop;
        }

        var directory = Path.Combine(appDataRoot, "avatars");
        if (!Directory.Exists(directory))
        {
            return null;
        }

        // 换过格式时目录里可能同时留着 agent.jpg / agent.png；取最近写入的那张。
        return AvatarExtensions
            .SelectMany(extension => Directory.EnumerateFiles(
                directory,
                "agent." + extension,
                SearchOption.TopDirectoryOnly))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string? ReadDesktopAvatarPath(string appDataRoot)
    {
        var path = Path.Combine(appDataRoot, "desktop.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "AgentAvatarPath", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    var value = property.Value.GetString();
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return null;
    }
}
