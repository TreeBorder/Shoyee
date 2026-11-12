namespace Shoyee.Desktop.Media.Cutout;

/// <summary>
/// 把图片背景抠成透明 PNG。
///
/// 各平台实现不同（macOS 走 Vision，其它平台走脚本或 photocraft），
/// 选择放在 <see cref="CutoutFactory"/>（组合根），实现内部不判断平台。
/// </summary>
public interface IPortraitCutout
{
    /// <summary>抠图；返回临时 PNG 路径，调用方负责删除。</summary>
    /// <param name="source">本地路径、<c>file://</c> 或 <c>http(s)</c> 图片地址。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="FileNotFoundException">源图不存在或读不到。</exception>
    /// <exception cref="NoSubjectException">图里没有识别出可抠的主体。</exception>
    /// <exception cref="InvalidOperationException">实现不可用或抠图失败。</exception>
    Task<string> CreateAsync(string source, CancellationToken cancellationToken = default);
}
