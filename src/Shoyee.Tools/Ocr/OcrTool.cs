using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Shoyee.Contracts.Options;
using Shoyee.Contracts.Rpc;
using Shoyee.Ocr;
using Shoyee.Tools.Composition;
using Shoyee.Tools.Files;

namespace Shoyee.Tools.Ocr;

/// <summary>
/// OCR 工具 <c>ocr_read</c>：把本地 PDF / Word / PowerPoint / 图片交给
/// <see cref="IOcrProvider"/> 按页识别，返回 JSON。
///
/// 默认只回前 20 页（<c>pageFrom</c> / <c>pageTo</c> 可调），并限制总输出字符数，
/// 避免一份几百页的文档一次塞爆上下文；完整页数在 <c>pageCount</c> 里。
/// 只读，不挂审批；两种模式都可用。
/// </summary>
public static class OcrTool
{
    /// <summary>工具名。</summary>
    public const string ToolName = "ocr_read";

    /// <summary>默认返回页数。</summary>
    private const int DefaultPages = 20;

    /// <summary>单次回执的文本上限（字符）。</summary>
    private const int MaxOutputChars = 200_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JsonWire.Display.Encoder,
    };

    /// <summary>构建 OCR 工具。</summary>
    /// <param name="config">工作区配置（相对路径与路径黑名单用）。</param>
    /// <param name="provider">OCR 供应商（null / 未配置 = 不挂载）。</param>
    /// <param name="pathPolicy">共享路径策略（null = 按配置新建）。</param>
    public static ToolDescriptor? Create(
        WorkspaceConfig config,
        IOcrProvider? provider,
        ToolPathPolicy? pathPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (provider is not { Configured: true } ocr)
        {
            return null;
        }

        var defaultDirectory = FileAccessTools.DefaultDirectory(config);
        pathPolicy ??= ToolPathPolicy.FromConfig(config);

        var tool = AIFunctionFactory.Create(
            async (
                [Description("要识别的本地文件：PDF、Word（doc/docx）、PowerPoint（ppt/pptx）或图片（png/jpeg/webp/gif/bmp/tiff）。绝对路径或相对默认工作目录。")] string path,
                [Description("识别方式（可选）：text_recognition（默认，纯文字的 Office 直接提字）或 rich_layout_recognition（全部逐页识别，带坐标标记）。")] string? purpose = null,
                [Description("从第几页开始返回，1 起（默认 1）。整份文件仍会被完整识别，这里只控制回执范围。")] int pageFrom = 1,
                [Description("返回到第几页（含）；0 = 从 pageFrom 起 20 页。")] int pageTo = 0,
                CancellationToken cancellationToken = default) =>
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return "OCR 失败：文件路径为空。";
                }

                var parsedPurpose = ParsePurpose(purpose, out var purposeError);
                if (purposeError is not null)
                {
                    return purposeError;
                }

                if (pageFrom < 1)
                {
                    return "pageFrom 必须从 1 开始。";
                }

                if (pageTo != 0 && pageTo < pageFrom)
                {
                    return "pageTo 必须大于等于 pageFrom（或传 0 用默认页数）。";
                }

                var full = FileAccessTools.Resolve(path, defaultDirectory);
                if (pathPolicy.Check(full) is { } denied)
                {
                    return "OCR " + denied;
                }

                if (!File.Exists(full))
                {
                    return $"OCR 失败：文件不存在（{full}）。";
                }

                try
                {
                    var result = await ocr
                        .RecognizeAsync(full, parsedPurpose, cancellationToken)
                        .ConfigureAwait(false);
                    return Serialize(result, pageFrom, pageTo);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return "OCR 失败：" + ex.Message;
                }
            },
            new AIFunctionFactoryOptions
            {
                Name = ToolName,
                Description = "识别本地 PDF / Word / PowerPoint / 图片中的文字，按页返回 JSON。"
                              + "默认只回前 20 页，可调 pageFrom/pageTo；页数很多时按范围读，别一次要完整份。",
            });

        return ToolDescriptor.Create(tool, ToolScope.All, writes: false, requiresApproval: false);
    }

    private static OcrPurpose ParsePurpose(string? value, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return OcrPurpose.TextRecognition;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "text_recognition":
            case "text":
                return OcrPurpose.TextRecognition;
            case "rich_layout_recognition":
            case "rich":
            case "layout":
                return OcrPurpose.RichLayoutRecognition;
            default:
                error = $"未知的 purpose：{value}（可选 text_recognition / rich_layout_recognition）。";
                return OcrPurpose.TextRecognition;
        }
    }

    private static string Serialize(OcrResult result, int pageFrom, int pageTo)
    {
        var pageCount = Math.Max(result.PageCount, result.Pages.Count);
        if (pageCount == 0)
        {
            return JsonSerializer.Serialize(
                new
                {
                    id = result.Id,
                    purpose = DeepSeekPurpose(result.Purpose),
                    pageCount = 0,
                    returnedFrom = 0,
                    returnedTo = 0,
                    truncated = false,
                    hasMore = false,
                    pages = Array.Empty<object>(),
                    usage = result.Usage,
                },
                JsonOptions);
        }

        var from = Math.Min(pageFrom, pageCount);
        var to = pageTo == 0
            ? Math.Min(pageCount, from + DefaultPages - 1)
            : Math.Min(pageTo, pageCount);

        var pages = new List<object>();
        var used = 0;
        var truncated = false;
        var returnedTo = from - 1;
        foreach (var page in result.Pages.Where(page => page.Index >= from - 1 && page.Index < to))
        {
            if (used >= MaxOutputChars)
            {
                truncated = true;
                break;
            }

            var text = page.Text;
            var remaining = MaxOutputChars - used;
            if (text.Length > remaining)
            {
                text = text[..remaining] + "\n…（已截断）";
                truncated = true;
            }

            used += text.Length;
            returnedTo = page.Index + 1;
            pages.Add(new { index = page.Index, text, finishReason = page.FinishReason });
            if (truncated)
            {
                break;
            }
        }

        return JsonSerializer.Serialize(
            new
            {
                id = result.Id,
                purpose = DeepSeekPurpose(result.Purpose),
                pageCount,
                returnedFrom = from,
                returnedTo,
                truncated,
                hasMore = returnedTo < pageCount,
                pages,
                usage = result.Usage,
            },
            JsonOptions);
    }

    private static string DeepSeekPurpose(OcrPurpose purpose)
        => purpose == OcrPurpose.RichLayoutRecognition ? "rich_layout_recognition" : "text_recognition";
}
