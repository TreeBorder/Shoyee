namespace Shoyee.Ocr;

/// <summary>OCR 的 Token 用量（仅供参考，不计费）。</summary>
/// <param name="InputTokens">输入 Token。</param>
/// <param name="OutputTokens">输出 Token。</param>
/// <param name="TotalTokens">输入与输出之和。</param>
public sealed record OcrUsage(int InputTokens, int OutputTokens, int TotalTokens);
