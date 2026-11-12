namespace Shoyee.Contracts.Options;

/// <summary>模型档位。三个档都走 OpenAI 兼容端点（自定义 base_url）。</summary>
/// <param name="Main">主模型（对话）。</param>
/// <param name="Small">小模型（摘要/标题/压缩/智能审批）。</param>
/// <param name="Vision">视觉（可空 = 不做图片分析）。</param>
/// <param name="Fallbacks">备用端点：任一档调用失败（网络/5xx/超时）就按顺序换下一个；主、小、视觉共用这份列表。</param>
public sealed record ModelProfiles(
    ModelEndpoint Main,
    ModelEndpoint Small,
    ModelEndpoint? Vision = null,
    IReadOnlyList<ModelEndpoint>? Fallbacks = null);

/// <summary>一个模型端点。</summary>
/// <param name="BaseUrl">OpenAI 兼容端点。</param>
/// <param name="ModelId">模型 id。</param>
/// <param name="ApiKeyEnv">存放 API key 的环境变量名。</param>
/// <param name="Temperature">温度（可空 = 端点默认）。</param>
/// <param name="MaxOutputTokens">输出上限（可空 = 端点默认）。按模型规格填，例如 DeepSeek 384K、MiMo-V2.6-Flash 128K。</param>
/// <param name="ContextLength">上下文窗口（可空 = 端点默认），用于压缩预算与桌面上下文占比。</param>
/// <param name="TimeoutSeconds">单次请求的网络超时（秒，可空 = 端点默认）；配了备用端点时建议给短的，别让上游一直挂着。</param>
public sealed record ModelEndpoint(
    string BaseUrl,
    string ModelId,
    string ApiKeyEnv,
    double? Temperature = null,
    int? MaxOutputTokens = null,
    int? ContextLength = null,
    int? TimeoutSeconds = null);
