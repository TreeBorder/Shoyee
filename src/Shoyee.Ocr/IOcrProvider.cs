namespace Shoyee.Ocr;

/// <summary>
/// OCR 能力（供应商无关；具体实现在 <c>Shoyee.Ocr.*</c>）。
/// 一次请求发送完整文件，按页返回识别结果。
/// </summary>
public interface IOcrProvider
{
    /// <summary>provider key（与 <c>ocr.providers.{key}</c> 一致）。</summary>
    string Name { get; }

    /// <summary>是否配置好了可用的 OCR 服务（未配置时工具不挂载）。</summary>
    bool Configured { get; }

    /// <summary>
    /// 识别一个本地文件（PDF / Word / PowerPoint / 图片）。
    /// 输入不合格（文件不存在、文件过大）与供应商失败都抛异常；工具层把原因转成可操作提示。
    /// </summary>
    /// <param name="filePath">本地文件绝对路径。</param>
    /// <param name="purpose">识别方式。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    Task<OcrResult> RecognizeAsync(
        string filePath,
        OcrPurpose purpose,
        CancellationToken cancellationToken = default);
}
