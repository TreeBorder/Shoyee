using System.Collections.ObjectModel;
using Shoyee.Contracts.Dtos;

namespace Shoyee.Desktop.ViewModels.Board;

/// <summary>看板详情面板：任务本体 + 直接子任务。</summary>
public sealed class BoardTaskDetailItem
{
    /// <summary>从 RPC 的 <see cref="BoardTaskDetailDto"/> 投影。</summary>
    /// <param name="detail">任务本体与子任务。</param>
    /// <param name="employees">员工花名册（英文 id → 中文名）。</param>
    public BoardTaskDetailItem(
        BoardTaskDetailDto detail,
        IReadOnlyDictionary<string, BoardEmployeeDto>? employees = null)
    {
        Task = new BoardTaskItem(detail.Task, employees);
        Children = new ObservableCollection<BoardTaskItem>(
            detail.Children.Select(child => new BoardTaskItem(child, employees)));
    }

    /// <summary>任务本体。</summary>
    public BoardTaskItem Task { get; }

    /// <summary>直接子任务。</summary>
    public ObservableCollection<BoardTaskItem> Children { get; }

    /// <summary>是否有子任务。</summary>
    public bool HasChildren => Children.Count > 0;

    /// <summary>子任务数量说明。</summary>
    public string ChildrenLabel => $"直接子任务 · {Children.Count}";
}
