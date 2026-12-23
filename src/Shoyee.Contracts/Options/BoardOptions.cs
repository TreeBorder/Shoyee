namespace Shoyee.Contracts.Options;

/// <summary>
/// 任务看板配置（可选集成）：只有 <see cref="Enabled"/> 为 true 且填了 <see cref="Url"/> 才启用，
/// 未配置的部署不注册看板服务，桌面端也不会显示入口。
///
/// <code>
/// "board": {
///   "enabled": true,
///   "url": "https://squad.taila384f8.ts.net",
///   "apiKeyEnv": "SQUAD_API_KEY"
/// }
/// </code>
/// </summary>
/// <param name="Enabled">总开关；默认关闭。</param>
/// <param name="Url">Squad REST 根地址（不带 <c>/api</c>）。</param>
/// <param name="ApiKeyEnv">可选 API Key 的环境变量名；Squad 未启用鉴权时留空。</param>
public sealed record BoardOptions(
    bool Enabled = false,
    string? Url = null,
    string? ApiKeyEnv = null)
{
    /// <summary>是否已配置到可以启用（开关打开 + 地址非空）。</summary>
    public bool IsEnabled => Enabled && !string.IsNullOrWhiteSpace(Url);

    /// <summary>规整后的根地址（去掉末尾斜杠）；未配置时为 null。</summary>
    public string? ResolveUrl()
        => IsEnabled ? Url!.TrimEnd('/') : null;

    /// <summary>从环境变量读 API Key；没配变量名或变量为空时返回 null。</summary>
    public string? ResolveApiKey()
        => string.IsNullOrWhiteSpace(ApiKeyEnv)
            ? null
            : Environment.GetEnvironmentVariable(ApiKeyEnv);
}
