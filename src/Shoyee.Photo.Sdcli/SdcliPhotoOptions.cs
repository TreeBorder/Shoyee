namespace Shoyee.Photo.Sdcli;

/// <summary>sdcli 配置（<c>photo.providers.sdcli</c>）。</summary>
/// <param name="Executable">成品入口（默认 <c>~/Tools/sdcli/sdcli</c>；支持 <c>~</c>）。</param>
/// <param name="ConfigPath">sdcli 的 <c>models.toml</c>；空 = 用入口自带的默认配置。</param>
/// <param name="Source">换脸源图；空 = 用桌面当前智能体头像（<c>appdata/avatars/agent.*</c>）。</param>
/// <param name="TimeoutSeconds">整次出图超时（秒）。全链实测约 215s，冷启动再留余量。</param>
/// <param name="Steps">采样步数；null = 用 sdcli 配置里的默认值。</param>
public sealed record SdcliPhotoOptions(
    string Executable = "~/Tools/sdcli/sdcli",
    string? ConfigPath = null,
    string? Source = null,
    int TimeoutSeconds = 600,
    int? Steps = null);
