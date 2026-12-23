namespace Shoyee.Ocr;

/// <summary>OCR 识别方式。</summary>
public enum OcrPurpose
{
    /// <summary>
    /// 不含图片的 Word / PowerPoint 直接提取文字，其他文件逐页识别。
    /// </summary>
    TextRecognition,

    /// <summary>所有文件都逐页识别，保留版式与坐标标记。</summary>
    RichLayoutRecognition,
}
