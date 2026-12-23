namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>排序依据下拉的一项。</summary>
public sealed class BoardSortOption
{
    /// <summary>创建一项排序依据。</summary>
    /// <param name="key">内部标识（updated / created / due / priority）。</param>
    /// <param name="label">下拉文案。</param>
    public BoardSortOption(string key, string label)
    {
        Key = key;
        Label = label;
    }

    /// <summary>内部标识。</summary>
    public string Key { get; }

    /// <summary>下拉文案。</summary>
    public string Label { get; }
}
