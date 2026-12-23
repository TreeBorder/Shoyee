namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>看板筛选下拉的一项（项目 / 员工 / 分割线哨兵）。</summary>
public sealed class BoardFilterOption
{
    /// <summary>创建一项筛选选项。</summary>
    /// <param name="value">传给 <c>board.tasks</c> 的值；null = 不限。</param>
    /// <param name="label">下拉里显示的中文文案。</param>
    /// <param name="isSeparator">true = 分割线哨兵（不可选）。</param>
    /// <param name="isUnassigned">true = 「未纳入项目」（客户端过滤空 project）。</param>
    /// <param name="count">该选项对应的任务数；-1 = 不显示数量。</param>
    public BoardFilterOption(
        string? value,
        string label,
        bool isSeparator = false,
        bool isUnassigned = false,
        int count = -1)
    {
        Value = value;
        Label = label;
        IsSeparator = isSeparator;
        IsUnassigned = isUnassigned;
        Count = count;
    }

    /// <summary>过滤值（项目原文 / 员工英文 id）；null = 全部 / 未纳入项目。</summary>
    public string? Value { get; }

    /// <summary>下拉文案（中文）。</summary>
    public string Label { get; }

    /// <summary>是否是分割线哨兵。</summary>
    public bool IsSeparator { get; }

    /// <summary>是否代表「未纳入项目」。</summary>
    public bool IsUnassigned { get; }

    /// <summary>对应任务数；-1 = 不显示数量。</summary>
    public int Count { get; }

    /// <summary>下拉文案；有数量时显示 <c>全部项目 · 606</c>。</summary>
    public string DisplayLabel => Count < 0 ? Label : $"{Label} · {Count}";

    /// <summary>创建一条不可选的分割线。</summary>
    public static BoardFilterOption Separator() => new(null, "", isSeparator: true);

    /// <inheritdoc />
    public override string ToString() => Label;
}
