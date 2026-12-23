using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Shoyee.Contracts.Options;
using Shoyee.Ocr;

namespace Shoyee.Ocr.DeepSeek;

/// <summary>
/// DeepSeek OCR 客户端（<c>POST /v1/tools/ocr</c>）：multipart 上传文件，按页返回识别结果。
///
/// 实测要点（来自官方文档）：
/// <list type="bullet">
/// <item>文件上限 100 MiB、1,000 页，识别总时长上限 180 秒；</item>
/// <item>识别过程中服务端持续发送换行符保活，换行属于 JSON 前导空白，整个响应体可直接解析；</item>
/// <item>识别开始后 HTTP 状态码已是 200，失败时响应体是 <c>{"error":{...}}</c>，必须检查；</item>
/// <item>只有上传阶段的 408/429/5xx 值得重试。</item>
/// </list>
///
/// API key 优先读 <see cref="DeepSeekOcrOptions.ApiKeyEnv"/>，没配就回落主/小模型端点的 key 环境变量。
/// </summary>
public sealed class DeepSeekOcrProvider : IOcrProvider, IDisposable
{
    /// <summary>官方文件大小上限。</summary>
    private const long MaxFileBytes = 100L * 1024 * 1024;

    private const int MaxAttempts = 3;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly DeepSeekOcrOptions _options;
    private readonly ModelProfiles? _models;
    private readonly string _baseUrl;
    private readonly TimeSpan _timeout;

    /// <summary>创建客户端。</summary>
    /// <param name="options">DeepSeek OCR 自己的配置节。</param>
    /// <param name="models">模型档位（key 没配在 ocr 节时回落用；可空）。</param>
    /// <param name="http">测试可注入的 HttpClient。</param>
    public DeepSeekOcrProvider(
        DeepSeekOcrOptions options,
        ModelProfiles? models = null,
        HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _models = models;
        _http = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        _ownsHttp = http is null;
        _baseUrl = options.BaseUrl.TrimEnd('/');
        _timeout = TimeSpan.FromSeconds(Math.Max(30, options.TimeoutSeconds));
    }

    /// <inheritdoc />
    public string Name => "deepseek";

    /// <inheritdoc />
    public bool Configured => !string.IsNullOrWhiteSpace(_baseUrl);

    /// <inheritdoc />
    public async Task<OcrResult> RecognizeAsync(
        string filePath,
        OcrPurpose purpose,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var file = new FileInfo(filePath);
        if (!file.Exists)
        {
            throw new FileNotFoundException("要识别的文件不存在。", filePath);
        }

        if (file.Length == 0)
        {
            throw new InvalidOperationException($"文件是空的：{filePath}");
        }

        if (file.Length > MaxFileBytes)
        {
            throw new InvalidOperationException(
                $"文件 {file.Length / 1024.0 / 1024.0:F1} MB 超过 OCR 上限（100 MiB）。");
        }

        var bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        var body = await SendAsync(bytes, file.Name, ToApiValue(purpose), cancellationToken)
            .ConfigureAwait(false);
        return Parse(body);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttp)
        {
            _http.Dispose();
        }
    }

    /// <summary>识别方式 → API 字段值。</summary>
    /// <param name="purpose">识别方式。</param>
    public static string ToApiValue(OcrPurpose purpose)
        => purpose switch
        {
            OcrPurpose.TextRecognition => "text_recognition",
            OcrPurpose.RichLayoutRecognition => "rich_layout_recognition",
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "未知的 OCR 识别方式。"),
        };

    /// <summary>API 字段值 → 识别方式；不认识返回 null。</summary>
    /// <param name="value">API 返回的 <c>purpose</c>。</param>
    public static OcrPurpose? FromApiValue(string? value)
        => value switch
        {
            "text_recognition" => OcrPurpose.TextRecognition,
            "rich_layout_recognition" => OcrPurpose.RichLayoutRecognition,
            _ => null,
        };

    private async Task<string> SendAsync(
        byte[] file,
        string fileName,
        string purpose,
        CancellationToken cancellationToken)
    {
        var apiKey = ResolveApiKey();
        var endpoint = BuildEndpoint(_baseUrl, "/v1/tools/ocr");

        for (var attempt = 1; ; attempt++)
        {
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(_timeout);

            using var form = new MultipartFormDataContent();
            var fileContent = new ByteArrayContent(file);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(fileContent, "file", fileName);
            form.Add(new StringContent(purpose), "purpose");

            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = form,
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    $"OCR 请求超时（{_timeout.TotalSeconds:F0}s）；文件太大时请拆分为更小的文件。");
            }

            using (response)
            {
                var body = await ReadBodyAsync(response, timeoutSource.Token, cancellationToken)
                    .ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return body;
                }

                if (attempt < MaxAttempts && IsRetryable(response.StatusCode))
                {
                    await Task.Delay(GetRetryDelay(response, attempt), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new HttpRequestException(
                    $"OCR 接口 HTTP {(int)response.StatusCode}：{Cut(body, 300)}",
                    null,
                    response.StatusCode);
            }
        }
    }

    /// <summary>拼端点；baseUrl 末尾带 <c>/v1</c> 时先去掉，避免出现 <c>/v1/v1</c>。</summary>
    private static string BuildEndpoint(string baseUrl, string path)
        => baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl[..^3] + path
            : baseUrl + path;

    /// <summary>读响应体；链接的超时令牌触发时转成可操作的超时错误。</summary>
    private static async Task<string> ReadBodyAsync(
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
            throw new TimeoutException("OCR 请求在读取响应时超时。");
        }
    }

    private static OcrResult Parse(string body)
    {        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("OCR 接口返回了无法解析的 JSON：" + ex.Message, ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("OCR 接口返回的不是 JSON 对象。");
            }

            // 识别开始后 HTTP 已是 200；失败时响应体是错误对象
            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                var message = ReadString(error, "message") ?? "未知错误";
                var code = ReadString(error, "code");
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(code) ? "OCR 识别失败：" + message : $"OCR 识别失败（{code}）：{message}");
            }

            var pages = new List<OcrPage>();
            if (root.TryGetProperty("pages", out var pagesElement) && pagesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pagesElement.EnumerateArray())
                {
                    var index = page.TryGetProperty("index", out var indexElement) && indexElement.TryGetInt32(out var parsedIndex)
                        ? parsedIndex
                        : pages.Count;
                    pages.Add(new OcrPage(
                        index,
                        ReadString(page, "text") ?? string.Empty,
                        ReadString(page, "finish_reason") ?? "stop"));
                }
            }

            var purpose = FromApiValue(ReadString(root, "purpose")) ?? OcrPurpose.TextRecognition;
            var pageCount = root.TryGetProperty("page_count", out var countElement) && countElement.TryGetInt32(out var parsedCount)
                ? parsedCount
                : pages.Count;

            return new OcrResult(
                ReadString(root, "id") ?? string.Empty,
                purpose,
                pageCount,
                pages,
                ReadUsage(root));
        }
    }

    private static OcrUsage? ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new OcrUsage(
            ReadInt(usage, "input_tokens"),
            ReadInt(usage, "output_tokens"),
            ReadInt(usage, "total_tokens"));
    }

    private static string? ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ReadInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    private string ResolveApiKey()
    {
        var names = new[]
        {
            _options.ApiKeyEnv,
            _models?.Main.ApiKeyEnv,
            _models?.Small.ApiKeyEnv,
        };
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name)
                && Environment.GetEnvironmentVariable(name) is { Length: > 0 } key)
            {
                return key;
            }
        }

        throw new InvalidOperationException(
            "OCR 缺少 API key：配置 ocr.providers.deepseek.apiKeyEnv，或设置主/小模型端点的 key 环境变量（默认 DEEPSEEK_API_KEY）。");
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
}
