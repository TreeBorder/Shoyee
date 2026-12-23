using CommunityToolkit.Mvvm.ComponentModel;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>状态筛选的一项；数量在每次拉任务列表后更新。</summary>
public sealed partial class BoardStatusFilter : ObservableObject
{
    /// <summary>创建一项状态筛选。</summary>
    /// <param name="key">状态字符串；null = 全部状态。</param>
    /// <param name="label">中文标题。</param>
    /// <param name="isSeparator">true = 分割线哨兵（不可选）。</param>
    public BoardStatusFilter(string? key, string label, bool isSeparator = false)
    {
        Key = key;
        Label = label;
        IsSeparator = isSeparator;
    }

    /// <summary>状态字符串（Pending / InProgress / …）；null = 全部。</summary>
    public string? Key { get; }

    /// <summary>中文标题。</summary>
    public string Label { get; }

    /// <summary>是否是分割线哨兵。</summary>
    public bool IsSeparator { get; }

    /// <summary>该状态的任务数量。</summary>
    [ObservableProperty]
    public partial int Count { get; set; }

    /// <summary>下拉文案：<c>待处理 · 14</c>。</summary>
    public string DisplayLabel => $"{Label} · {Count}";

    /// <summary>创建一条不可选的分割线。</summary>
    public static BoardStatusFilter Separator() => new(null, "", isSeparator: true);

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(DisplayLabel));
}
