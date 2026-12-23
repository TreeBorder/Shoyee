namespace Shoyee.Voice.DeepSeek;

/// <summary>DeepSeek 语音配置（<c>voice.providers.deepseek</c> 节）。</summary>
/// <param name="BaseUrl">API 根地址（<c>https://api.deepseek.com</c>；末尾写 <c>/v1</c> 也兼容）。</param>
/// <param name="ApiKeyEnv">API key 的环境变量名。</param>
/// <param name="Voice">默认音色：<c>stella</c>（海星，女声）或 <c>tide</c>（暗潮，男声）。</param>
/// <param name="Format">合成输出格式：<c>wav</c>（默认）或 <c>pcm</c>（24 kHz / 16-bit / 单声道原始数据）。</param>
/// <param name="FilterMarkdown">朗读前是否去掉 Markdown 格式（默认 true）。</param>
/// <param name="TimeoutSeconds">单次请求超时（秒；合成长文会慢，别调太小）。</param>
public sealed record DeepSeekVoiceOptions(
    string BaseUrl = "https://api.deepseek.com",
    string ApiKeyEnv = "DEEPSEEK_API_KEY",
    string Voice = "stella",
    string Format = "wav",
    bool FilterMarkdown = true,
    int TimeoutSeconds = 150);
