using System.Globalization;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>时间筛选：把下拉选项换算成 Squad 的 <c>date</c> 区间（按 UTC 日期）。</summary>
public sealed class BoardTimeFilter
{
    /// <summary>创建一项时间筛选。</summary>
    /// <param name="key">内部标识（today / 7d / 30d / 90d / all）。</param>
    /// <param name="label">下拉文案。</param>
    public BoardTimeFilter(string key, string label)
    {
        Key = key;
        Label = label;
    }

    /// <summary>内部标识。</summary>
    public string Key { get; }

    /// <summary>下拉文案。</summary>
    public string Label { get; }

    /// <summary>按 UTC 今天换算成 Squad 的 date 参数。</summary>
    /// <param name="utcToday">UTC 日期（时间部分会被忽略）。</param>
    public string GetDate(DateTime utcToday) => Key switch
    {
        "today" => Single(utcToday),
        "7d" => Range(utcToday, 7),
        "90d" => Range(utcToday, 90),
        "all" => "all",
        _ => Range(utcToday, 30),
    };

    private static string Single(DateTime day)
    {
        var text = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{text},{text}";
    }

    private static string Range(DateTime utcToday, int days)
    {
        var start = utcToday.AddDays(-(days - 1));
        return $"{start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)},"
               + utcToday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
