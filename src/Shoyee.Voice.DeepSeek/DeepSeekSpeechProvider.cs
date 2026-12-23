using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Shoyee.Voice;

namespace Shoyee.Voice.DeepSeek;

/// <summary>
/// DeepSeek 语音客户端：合成 <c>POST /v1/tools/tts</c>（JSON → 音频字节流）、
/// 转写 <c>POST /v1/tools/asr</c>（multipart → JSON 文本）。
///
/// 与 MiMo 的差异（来自官方文档）：
/// <list type="bullet">
/// <item>合成只认 <c>voice_id</c>（stella / tide），没有风格标签、音频标签与音色设计；</item>
/// <item>合成结果直接是音频字节，不是 base64 JSON；</item>
/// <item>转写只收 16-bit PCM WAV 或 Ogg Opus，≤ 8 MiB、≤ 120 秒，不支持流式与分段。</item>
/// </list>
///
/// 只对 408/429/5xx 重试（与 Web/MiMo 一致）；超时按次控制，不让 HttpClient 全局超时。
/// </summary>
public sealed class DeepSeekSpeechProvider : ISpeechSynthesizer, ISpeechTranscriber, IDisposable
{
    /// <summary>官方转写上传上限。</summary>
    private const long MaxAsrBytes = 8L * 1024 * 1024;

    private const int MaxAttempts = 3;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly DeepSeekVoiceOptions _options;
    private readonly ILogger<DeepSeekSpeechProvider>? _logger;
    private readonly string _baseUrl;
    private readonly TimeSpan _timeout;
    private readonly string _format;

    /// <summary>创建客户端。</summary>
    /// <param name="options">DeepSeek 语音自己的配置节。</param>
    /// <param name="http">测试可注入的 HttpClient。</param>
    /// <param name="logger">日志（可空）。</param>
    public DeepSeekSpeechProvider(
        DeepSeekVoiceOptions options,
        HttpClient? http = null,
        ILogger<DeepSeekSpeechProvider>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _logger = logger;
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _ownsHttp = http is null;
        _baseUrl = options.BaseUrl.TrimEnd('/');
        _timeout = TimeSpan.FromSeconds(Math.Max(30, options.TimeoutSeconds));

        _format = (options.Format ?? "wav").Trim().ToLowerInvariant();
        if (_format is not ("wav" or "pcm"))
        {
            throw new InvalidOperationException(
                $"DeepSeek 合成格式只支持 wav / pcm（当前配置：{options.Format}）。");
        }
    }

    /// <inheritdoc />
    public string Name => "deepseek";

    /// <inheritdoc />
    public bool Configured => !string.IsNullOrWhiteSpace(_baseUrl);

    /// <inheritdoc />
    public string VoiceGuide => DeepSeekVoiceGuide.Text;

    /// <inheritdoc />
    public async Task<SynthesizedAudio> SynthesizeAsync(
        SynthesisRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new ArgumentException("要合成的文本为空。", nameof(request));
        }

        var voice = string.IsNullOrWhiteSpace(request.Voice)
            ? (_options.Voice is { Length: > 0 } configured ? configured : "stella")
            : request.Voice.Trim();
        if (voice is not ("stella" or "tide"))
        {
            throw new InvalidOperationException(
                $"未知的 DeepSeek 音色：{voice}（可选 stella / tide）。");
        }

        var payload = JsonSerializer.Serialize(
            new TtsRequest
            {
                Text = request.Text,
                VoiceId = voice,
                Format = _format,
                FilterMarkdown = _options.FilterMarkdown,
            },
            JsonOptions);

        var (data, contentType) = await SendAsync(
                "/v1/tools/tts",
                new StringContent(payload, Encoding.UTF8, "application/json"),
                cancellationToken)
            .ConfigureAwait(false);

        if (data.Length == 0)
        {
            throw new InvalidOperationException("DeepSeek 返回了空音频。");
        }

        // 以配置为准（pcm 的 Content-Type 是 audio/pcm，wav 是 audio/wav）
        var mime = _format == "pcm" ? "audio/pcm" : "audio/wav";
        if (!string.IsNullOrWhiteSpace(contentType)
            && contentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            && contentType.Contains("pcm", StringComparison.OrdinalIgnoreCase))
        {
            mime = "audio/pcm";
        }

        _logger?.LogInformation(
            "DeepSeek 语音合成完成：{Bytes} 字节（{Voice}，{Format}）",
            data.Length,
            voice,
            _format);
        return new SynthesizedAudio(data, mime, "." + _format);
    }

    /// <inheritdoc />
    public async Task<TranscriptionResult?> TranscribeAsync(
        string audioPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(audioPath);
        var file = new FileInfo(audioPath);
        if (!file.Exists)
        {
            throw new FileNotFoundException("音频文件不存在。", audioPath);
        }

        var extension = Path.GetExtension(audioPath).ToLowerInvariant();
        var (mime, formatError) = ValidateAsrAudio(file, extension);
        if (formatError is not null)
        {
            throw new NotSupportedException(formatError);
        }

        if (file.Length > MaxAsrBytes)
        {
            throw new InvalidOperationException(
                $"音频 {file.Length / 1024.0 / 1024.0:F1} MB 超过 DeepSeek 转写上限（8 MiB）；请先缩短或压缩。");
        }

        var bytes = await File.ReadAllBytesAsync(audioPath, cancellationToken).ConfigureAwait(false);
        MultipartFormDataContent? form = new();
        try
        {
            var fileContent = new ByteArrayContent(bytes);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(mime!);
            form.Add(fileContent, "file", file.Name);

            var (body, _) = await SendAsync("/v1/tools/asr", form, cancellationToken).ConfigureAwait(false);
            form = null; // SendAsync 发出的请求已释放它
            var text = ParseAsrText(Encoding.UTF8.GetString(body));
            if (string.IsNullOrWhiteSpace(text))
            {
                _logger?.LogWarning("DeepSeek 转写返回空文本：{File}", Path.GetFileName(audioPath));
                return null;
            }

            _logger?.LogInformation(
                "DeepSeek 转写完成：{File} → {Chars} 字",
                Path.GetFileName(audioPath),
                text.Length);
            return new TranscriptionResult(text.Trim());
        }
        finally
        {
            form?.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }

    /// <summary>
    /// 校验转写输入格式，与官方限制对齐：
    /// 16-bit PCM WAV（采样率 8k/16k/22050/24k/32k/44.1k/48k，单/双声道）或 Ogg Opus。
    /// </summary>
    private static (string? Mime, string? Error) ValidateAsrAudio(FileInfo file, string extension)
    {
        switch (extension)
        {
            case ".ogg":
            case ".opus":
                return ("audio/ogg", null);
            case ".wav":
                if (!WavHeader.TryRead(file.FullName, out var header))
                {
                    return (null, "无法解析 WAV 头；DeepSeek 转写只收 16-bit PCM WAV 或 Ogg Opus。");
                }

                if (header.FormatTag != 1 || header.BitsPerSample != 16)
                {
                    return (null, "DeepSeek 转写只收 16-bit PCM WAV（当前不是 PCM 或位深不是 16）。");
                }

                if (header.ChannelCount is not (1 or 2))
                {
                    return (null, $"DeepSeek 转写只收单声道或双声道 WAV（当前 {header.ChannelCount} 声道）。");
                }

                if (header.SampleRate is not (8000 or 16000 or 22050 or 24000 or 32000 or 44100 or 48000))
                {
                    return (null, $"DeepSeek 转写不支持 {header.SampleRate} Hz 的 WAV；请转成 8000/16000/22050/24000/32000/44100/48000 Hz。");
                }

                return ("audio/wav", null);
            default:
                return (null, $"DeepSeek 转写只收 16-bit PCM WAV 或 Ogg Opus（当前：{extension}）；先转码再试。");
        }
    }

    private async Task<(byte[] Data, string? ContentType)> SendAsync(
        string path,
        HttpContent content,
        CancellationToken cancellationToken)
    {
        var apiKey = ResolveApiKey();
        for (var attempt = 1; ; attempt++)
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(_timeout);

            using var request = new HttpRequestMessage(HttpMethod.Post, BuildEndpoint(_baseUrl, path))
            {
                Content = content,
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"语音请求超时（{_timeout.TotalSeconds:F0}s）。");
            }

            using (response)
            {
                if (response.IsSuccessStatusCode)
                {
                    var data = await ReadBytesAsync(response, timeoutSource.Token, cancellationToken)
                        .ConfigureAwait(false);
                    return (data, response.Content.Headers.ContentType?.MediaType);
                }

                var body = await ReadStringAsync(response, timeoutSource.Token, cancellationToken)
                    .ConfigureAwait(false);
                if (attempt < MaxAttempts && IsRetryable(response.StatusCode))
                {
                    content = await CloneContentAsync(content, cancellationToken).ConfigureAwait(false);
                    await Task.Delay(GetRetryDelay(response, attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new HttpRequestException(
                    $"语音接口 HTTP {(int)response.StatusCode}：{Cut(body, 300)}",
                    null,
                    response.StatusCode);
            }
        }
    }

    private static async Task<byte[]> ReadBytesAsync(
        HttpResponseMessage response,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsByteArrayAsync(timeoutToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("语音请求在读取响应时超时。");
        }
    }

    private static async Task<string> ReadStringAsync(
        HttpResponseMessage response,
        CancellationToken timeoutToken,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(timeoutToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("语音请求在读取错误响应时超时。");
        }
    }

    /// <summary>
    /// <see cref="HttpContent"/> 只能发送一次；重试时按原类型重建。
    /// </summary>
    private static async Task<HttpContent> CloneContentAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var bytes = await content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var clone = new ByteArrayContent(bytes);
        foreach (var header in content.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return clone;
    }

    private static string ParseAsrText(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("DeepSeek 转写返回的不是 JSON 对象。");
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var message = error.TryGetProperty("message", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : "未知错误";
                throw new InvalidOperationException("DeepSeek 转写失败：" + message);
            }

            return root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                ? text.GetString() ?? string.Empty
                : string.Empty;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("DeepSeek 转写返回了无法解析的 JSON：" + ex.Message, ex);
        }
    }

    /// <summary>拼端点；baseUrl 末尾带 <c>/v1</c> 时先去掉，避免出现 <c>/v1/v1</c>。</summary>
    private static string BuildEndpoint(string baseUrl, string path)
        => baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl[..^3] + path
            : baseUrl + path;

    private string ResolveApiKey()
    {
        var envName = string.IsNullOrWhiteSpace(_options.ApiKeyEnv) ? "DEEPSEEK_API_KEY" : _options.ApiKeyEnv;
        if (Environment.GetEnvironmentVariable(envName) is { Length: > 0 } key)
        {
            return key;
        }

        throw new InvalidOperationException(
            $"语音工具缺少 API key：设置环境变量 {envName}（对应 voice.providers.deepseek.apiKeyEnv）。");
    }

    private static bool IsRetryable(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return delta;
        }

        if (response.Headers.RetryAfter?.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                return wait > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : wait;
            }
        }

        return TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt - 1));
    }

    private static string Cut(string text, int max)
        => text.Length <= max ? text : text[..max] + "\n…（已截断）";

    private sealed class TtsRequest
    {
        [JsonPropertyName("text")]
        public required string Text { get; init; }

        [JsonPropertyName("voice_id")]
        public string? VoiceId { get; init; }

        [JsonPropertyName("format")]
        public string? Format { get; init; }

        [JsonPropertyName("filter_markdown")]
        public bool? FilterMarkdown { get; init; }
    }
}
