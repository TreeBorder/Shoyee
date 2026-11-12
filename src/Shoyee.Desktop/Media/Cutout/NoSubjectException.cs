namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 图里没有识别出可抠的主体。
///
/// 与「实现不可用 / 进程失败」分开：这是图片本身的问题，
/// 界面应当直接告诉用户换一张，而不是提示去装工具。
/// </summary>
public sealed class NoSubjectException : Exception
{
    /// <summary>创建异常。</summary>
    public NoSubjectException()
        : base("这张图没有识别出可抠的主体，换一张背景干净的图再试。")
    {
    }
}
