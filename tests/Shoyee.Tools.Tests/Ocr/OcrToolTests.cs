using System.Text.Json;
using Microsoft.Extensions.AI;
using Shoyee.Contracts.Options;
using Shoyee.Ocr;
using Shoyee.Tools.Ocr;
using Xunit;

namespace Shoyee.Tools.Tests.Ocr;

public sealed class OcrToolTests
{
    [Fact]
    public async Task Read_DefaultsToFirstTwentyPages_AndReportsMore()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-ocr-tool-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        try
        {
            var tool = Tool(new FakeOcrProvider(30));

            var result = await tool.InvokeAsync(new AIFunctionArguments { ["path"] = path });

            using var doc = JsonDocument.Parse(result?.ToString() ?? "{}");
            var root = doc.RootElement;
            Assert.Equal(30, root.GetProperty("pageCount").GetInt32());
            Assert.Equal(20, root.GetProperty("pages").GetArrayLength());
            Assert.Equal(1, root.GetProperty("returnedFrom").GetInt32());
            Assert.Equal(20, root.GetProperty("returnedTo").GetInt32());
            Assert.True(root.GetProperty("hasMore").GetBoolean());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Read_PageRange_ReturnsRequestedSlice()
    {
        var path = Path.Combine(Path.GetTempPath(), $"shoyee-ocr-tool-{Guid.NewGuid():N}.pdf");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        try
        {
            var tool = Tool(new FakeOcrProvider(30));

            var result = await tool.InvokeAsync(new AIFunctionArguments
            {
                ["path"] = path,
                ["pageFrom"] = 21,
                ["pageTo"] = 30,
            });

            using var doc = JsonDocument.Parse(result?.ToString() ?? "{}");
            var root = doc.RootElement;
            Assert.Equal(10, root.GetProperty("pages").GetArrayLength());
            Assert.Equal(21, root.GetProperty("returnedFrom").GetInt32());
            Assert.False(root.GetProperty("hasMore").GetBoolean());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Read_UnknownPurpose_ReturnsExplanation()
    {
        var tool = Tool(new FakeOcrProvider(1));

        var result = await tool.InvokeAsync(new AIFunctionArguments
        {
            ["path"] = "/tmp/none.pdf",
            ["purpose"] = "magic",
        });

        Assert.Contains("text_recognition", result?.ToString());
    }

    private static AIFunction Tool(IOcrProvider provider)
    {
        var config = new WorkspaceConfig(
            Path.Combine(Path.GetTempPath(), "shoyee-ocr-" + Guid.NewGuid().ToString("N")),
            new ModelProfiles(
                new ModelEndpoint("http://localhost", "m", "KEY"),
                new ModelEndpoint("http://localhost", "s", "KEY")),
            new ChannelAccounts(),
            new ProactiveOptions(new HeartbeatOptions()),
            new ToolOptions());

        return (AIFunction)OcrTool.Create(config, provider)!.Tool;
    }

    private sealed class FakeOcrProvider(int pageCount) : IOcrProvider
    {
        public string Name => "fake";

        public bool Configured => true;

        public Task<OcrResult> RecognizeAsync(
            string filePath,
            OcrPurpose purpose,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new OcrResult(
                "ocr-test",
                purpose,
                pageCount,
                Enumerable.Range(0, pageCount)
                    .Select(index => new OcrPage(index, $"第 {index + 1} 页", "stop"))
                    .ToList()));
    }
}
