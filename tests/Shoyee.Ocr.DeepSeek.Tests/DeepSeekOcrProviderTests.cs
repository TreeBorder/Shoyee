using System.Net;
using System.Text;
using Shoyee.Contracts.Options;
using Shoyee.Ocr.DeepSeek;
using Xunit;

namespace Shoyee.Ocr.DeepSeek.Tests;

/// <summary>
/// DeepSeek OCR 客户端：multipart 请求、响应解析与错误处理。
/// 不连真网——HttpClient 由 <see cref="StubHandler"/> 假造。
/// </summary>
public sealed class DeepSeekOcrProviderTests
{
    private const string KeyEnv = "SHOYEE_TEST_OCR_KEY";

    [Fact]
    public async Task Recognize_SendsMultipartAndParsesPages()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "sk-test");
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-ocr-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(path, "%PDF-1.4"u8.ToArray());

        try
        {
            string? requestPath = null;
            string? auth = null;
            string? body = null;
            var handler = new StubHandler(request =>
            {
                requestPath = request.RequestUri?.AbsolutePath;
                auth = request.Headers.Authorization?.ToString();
                body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return Json(
                    """
                    {
                      "id": "ocr-1",
                      "object": "ocr.result",
                      "created": 1762790000,
                      "purpose": "rich_layout_recognition",
                      "page_count": 2,
                      "pages": [
                        {"index": 0, "text": "第一页", "finish_reason": "stop"},
                        {"index": 1, "text": "第二页", "finish_reason": "length"}
                      ],
                      "usage": {"input_tokens": 10, "output_tokens": 4, "total_tokens": 14}
                    }
                    """);
            });
            var provider = Provider(handler);

            var result = await provider.RecognizeAsync(path, OcrPurpose.RichLayoutRecognition);

            Assert.Equal("/v1/tools/ocr", requestPath);
            Assert.Equal("Bearer sk-test", auth);
            Assert.Contains("rich_layout_recognition", body);
            Assert.Contains("filename=", body);
            Assert.Equal(2, result.PageCount);
            Assert.Equal(OcrPurpose.RichLayoutRecognition, result.Purpose);
            Assert.Equal("第一页", result.Pages[0].Text);
            Assert.Equal("length", result.Pages[1].FinishReason);
            Assert.Equal(14, result.Usage!.TotalTokens);
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Recognize_ErrorObjectOn200_ThrowsActionableError()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "sk-test");
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-ocr-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);

        try
        {
            var provider = Provider(new StubHandler(_ => Json(
                """{"error":{"message":"OCR did not finish in time","type":"gateway_timeout_error","code":"gateway_timeout_error"}}""")));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.RecognizeAsync(path, OcrPurpose.TextRecognition));

            Assert.Contains("gateway_timeout_error", error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task MissingKey_ReturnsActionableError()
    {
        Environment.SetEnvironmentVariable(KeyEnv, null);
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-ocr-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);

        try
        {
            var provider = Provider(new StubHandler(_ => Json("""{"pages":[]}""")));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.RecognizeAsync(path, OcrPurpose.TextRecognition));

            Assert.Contains("API key", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static DeepSeekOcrProvider Provider(HttpMessageHandler handler)
        => new(
            new DeepSeekOcrOptions("https://api.deepseek.com", KeyEnv, 30),
            new ModelProfiles(
                new ModelEndpoint("https://api.deepseek.com", "deepseek-flash", KeyEnv),
                new ModelEndpoint("https://api.deepseek.com", "deepseek-flash", KeyEnv)),
            new HttpClient(handler));

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
