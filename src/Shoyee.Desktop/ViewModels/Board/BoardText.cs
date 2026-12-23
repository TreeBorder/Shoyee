using System.Globalization;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>任务看板共用的展示文案（状态 / 优先级 / 时间的人话）。</summary>
internal static class BoardText
{
    /// <summary>看板固定列顺序：待处理、进行中、失败、最近完成、最近取消。</summary>
    public static IReadOnlyList<string> ColumnOrder { get; } =
        ["Pending", "InProgress", "Failed", "Completed", "Cancelled"];

    /// <summary>列标题。</summary>
    /// <param name="status">状态字符串（Pending / InProgress / Failed / Completed / Cancelled）。</param>
    public static string ColumnTitle(string status) => status switch
    {
        "Pending" => "待处理",
        "InProgress" => "进行中",
        "Failed" => "失败",
        "Completed" => "最近完成",
        "Cancelled" => "最近取消",
        _ => status,
    };

    /// <summary>单个任务的状态徽标文案。</summary>
    /// <param name="status">状态字符串。</param>
    public static string Status(string status) => status switch
    {
        "Pending" => "待处理",
        "InProgress" => "进行中",
        "Failed" => "失败",
        "Completed" => "已完成",
        "Cancelled" => "已取消",
        _ => status,
    };

    /// <summary>优先级的人话。</summary>
    /// <param name="priority">Low / Normal / High / Urgent。</param>
    public static string Priority(string priority) => priority switch
    {
        "Low" => "低",
        "Normal" => "普通",
        "High" => "高",
        "Urgent" => "紧急",
        _ => priority,
    };

    /// <summary>卡片上的优先级记号（空 = 普通优先级，不占位）。</summary>
    /// <param name="priority">Low / Normal / High / Urgent。</param>
    public static string PriorityMark(string priority) => priority switch
    {
        "Urgent" => "!!!",
        "High" => "!!",
        "Low" => "▽",
        _ => "",
    };

    /// <summary>空列表的说明。</summary>
    public const string EmptyListText = "没有符合条件的任务";

    /// <summary>优先级排序权重：紧急 → 高 → 普通 → 低。</summary>
    /// <param name="priority">优先级字符串。</param>
    public static int PriorityRank(string priority) => priority switch
    {
        "Urgent" => 0,
        "High" => 1,
        "Normal" => 2,
        "Low" => 3,
        _ => 4,
    };

    /// <summary>本地时间（没有值时给破折号）。</summary>
    /// <param name="value">UTC / 带偏移的时间。</param>
    public static string Time(DateTimeOffset? value)
        => value is { } time ? time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "—";

    /// <summary>列表卡片上的任务时间（<c>MM-dd HH:mm</c>；没有值时给破折号）。</summary>
    /// <param name="value">更新时间或创建时间。</param>
    public static string TaskTime(DateTimeOffset? value)
        => value is { } time ? time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "—";

    /// <summary>截止时间（没有值时不显示）。</summary>
    /// <param name="value">截止时间。</param>
    public static string Due(DateTimeOffset? value)
        => value is { } time ? time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
}
