namespace Shoyee.Ocr.DeepSeek;

/// <summary>DeepSeek OCR 配置（<c>ocr.providers.deepseek</c> 节）。</summary>
/// <param name="BaseUrl">API 根地址（<c>https://api.deepseek.com</c>；末尾写 <c>/v1</c> 也兼容）。</param>
/// <param name="ApiKeyEnv">API key 的环境变量名；留空时回落到主模型/小模型的 key。</param>
/// <param name="TimeoutSeconds">单次请求超时（秒）。识别总时长本身上限 180 秒，别调太小。</param>
public sealed record DeepSeekOcrOptions(
    string BaseUrl = "https://api.deepseek.com",
    string ApiKeyEnv = "DEEPSEEK_API_KEY",
    int TimeoutSeconds = 220);
