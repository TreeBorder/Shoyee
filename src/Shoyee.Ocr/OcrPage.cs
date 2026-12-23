namespace Shoyee.Ocr;

/// <summary>单页识别结果。</summary>
/// <param name="Index">页码，从 0 开始。</param>
/// <param name="Text">该页的模型原始输出（可能带 <c>&lt;｜ref｜&gt;</c> / <c>&lt;｜box｜&gt;</c> 标记）。</param>
/// <param name="FinishReason"><c>stop</c> = 完整；<c>length</c> = 输出达到上限、该页不完整。</param>
public sealed record OcrPage(int Index, string Text, string FinishReason);
