using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Shoyee.Voice;
using Shoyee.Voice.DeepSeek;
using Xunit;

namespace Shoyee.Voice.DeepSeek.Tests;

/// <summary>
/// DeepSeek 语音客户端：合成请求体、音频响应、转写 multipart 与格式校验。
/// 不连真网——HttpClient 由 <see cref="StubHandler"/> 假造。
/// </summary>
public sealed class DeepSeekSpeechProviderTests
{
    private const string KeyEnv = "SHOYEE_TEST_DEEPSEEK_VOICE_KEY";

    [Fact]
    public async Task Synthesize_PostsJsonAndReturnsAudioBytes()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "sk-test");
        var audio = Encoding.ASCII.GetBytes("RIFF0000WAVEfake-audio-bytes");
        try
        {
            string? path = null;
            string? auth = null;
            string? body = null;
            using var provider = Create(new StubHandler(request =>
            {
                path = request.RequestUri?.AbsolutePath;
                auth = request.Headers.Authorization?.ToString();
                body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return Audio(audio, "audio/wav");
            }));

            var result = await provider.SynthesizeAsync(new SynthesisRequest("你好", Voice: "tide"));

            Assert.Equal("/v1/tools/tts", path);
            Assert.Equal("Bearer sk-test", auth);
            Assert.Equal(audio, result.Data);
            Assert.Equal("audio/wav", result.Mime);
            Assert.Equal(".wav", result.Extension);

            using var doc = JsonDocument.Parse(body!);
            Assert.Equal("你好", doc.RootElement.GetProperty("text").GetString());
            Assert.Equal("tide", doc.RootElement.GetProperty("voice_id").GetString());
            Assert.Equal("wav", doc.RootElement.GetProperty("format").GetString());
            Assert.True(doc.RootElement.GetProperty("filter_markdown").GetBoolean());
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
        }
    }

    [Fact]
    public async Task Synthesize_UnknownVoice_Throws()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "sk-test");
        try
        {
            using var provider = Create(new StubHandler(_ => Audio([1], "audio/wav")));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => provider.SynthesizeAsync(new SynthesisRequest("你好", Voice: "nope")));

            Assert.Contains("stella", error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
        }
    }

    [Fact]
    public async Task Transcribe_SendsWavMultipartAndParsesText()
    {
        Environment.SetEnvironmentVariable(KeyEnv, "sk-test");
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-asr-{Guid.NewGuid():N}.wav");
        WriteWav(path, sampleRate: 16000, bits: 16, channels: 1);

        try
        {
            string? requestPath = null;
            string? body = null;
            using var provider = Create(new StubHandler(request =>
            {
                requestPath = request.RequestUri?.AbsolutePath;
                body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return Json("""{"request_id":"req-1","text":"上海今天天气怎么样？","duration_ms":3200}""");
            }));

            var result = await provider.TranscribeAsync(path);

            Assert.Equal("/v1/tools/asr", requestPath);
            Assert.Equal("上海今天天气怎么样？", result!.Text);
            Assert.Contains("name=file", body);
            Assert.Contains("audio/wav", body);
        }
        finally
        {
            Environment.SetEnvironmentVariable(KeyEnv, null);
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Transcribe_NonWavOrOpus_ThrowsActionableError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-asr-{Guid.NewGuid():N}.mp3");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);

        try
        {
            using var provider = Create(new StubHandler(_ => Json("""{"text":"x"}""")));

            var error = await Assert.ThrowsAsync<NotSupportedException>(() => provider.TranscribeAsync(path));

            Assert.Contains("Ogg Opus", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Transcribe_NonPcmWav_ThrowsActionableError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-asr-{Guid.NewGuid():N}.wav");
        WriteWav(path, sampleRate: 16000, bits: 8, channels: 1);

        try
        {
            using var provider = Create(new StubHandler(_ => Json("""{"text":"x"}""")));

            var error = await Assert.ThrowsAsync<NotSupportedException>(() => provider.TranscribeAsync(path));

            Assert.Contains("16-bit PCM", error.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static DeepSeekSpeechProvider Create(HttpMessageHandler handler)
        => new(
            new DeepSeekVoiceOptions("https://api.deepseek.com", KeyEnv, TimeoutSeconds: 30),
            new HttpClient(handler));

    private static HttpResponseMessage Json(string body)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage Audio(byte[] data, string mime)
        => new(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(data)
            {
                Headers = { ContentType = new MediaTypeHeaderValue(mime) },
            },
        };

    private static void WriteWav(string path, int sampleRate, int bits, int channels)
    {
        var data = new byte[channels * bits / 8 * 10];
        var byteRate = sampleRate * channels * bits / 8;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + data.Length);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);          // PCM
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(byteRate);
        writer.Write((short)(channels * bits / 8));
        writer.Write((short)bits);
        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
