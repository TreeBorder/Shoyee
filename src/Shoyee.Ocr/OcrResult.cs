namespace Shoyee.Ocr;

/// <summary>一次 OCR 的完整结果（按页）。</summary>
/// <param name="Id">本次识别的 ID。</param>
/// <param name="Purpose">请求的识别方式。</param>
/// <param name="PageCount">页数，等于 <paramref name="Pages"/> 的长度。</param>
/// <param name="Pages">逐页结果，按页序排列。</param>
/// <param name="Usage">Token 用量（可空）。</param>
public sealed record OcrResult(
    string Id,
    OcrPurpose Purpose,
    int PageCount,
    IReadOnlyList<OcrPage> Pages,
    OcrUsage? Usage = null);
