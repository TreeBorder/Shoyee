using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Shoyee.Contracts.Options;
using Shoyee.Tools.Files;
using Shoyee.Tools.Process;
using Shoyee.Tools.Shell;

namespace Shoyee.Tools.Approval;

/// <summary>
/// 工具审批策略（接框架 <see cref="ToolApprovalAgentOptions.AutoApprovalRules"/>）：
/// **工作区 + 本地笔记库根内的文件写入免审批**；白名单外写入、危险命令一律浮出待审批。
/// 只读 <c>file_access_*</c> 不挂审批；索引写库不挂审批；MCP 保持 Secretary 的做法（不包装，交给服务端自己把关）。
/// </summary>
public static class ToolApprovalRules
{
    /// <summary><c>file_access_*</c> 工具族前缀。</summary>
    private const string FileAccessPrefix = "file_access_";

    /// <summary>路径参数名（文件工具统一用 <c>path</c>）。</summary>
    private static readonly string[] PathArguments = ["path"];

    /// <summary>
    /// 白名单规则：<c>file_access_*</c> 且路径落在工作区 / 笔记库根 / 配置的额外免审批根内 → 自动放行；
    /// 其余返回 false（走 HITL）。
    /// </summary>
    /// <param name="config">工作区配置。</param>
    /// <param name="notesRoot">本地笔记库根（未配置 / 远端 provider 传 null）。</param>
    /// <param name="onDenied">未自动放行时的诊断回调（工具名、原始路径、解析后的真实路径）；可空。</param>
    public static Func<ToolAutoApprovalRuleContext, ValueTask<bool>> WorkspacePathsAutoApprovalRule(
        WorkspaceConfig config,
        string? notesRoot = null,
        Action<string>? onDenied = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        return context => ValueTask.FromResult(
            IsFileAccessApproved(config, notesRoot, context.FunctionCallContent, onDenied));
    }

    /// <summary>
    /// 受限终端规则：<c>terminal</c> / <c>process_start</c> 且命令不危险 → 自动放行；危险命令返回 false → 浮出审批。
    /// </summary>
    public static Func<ToolAutoApprovalRuleContext, ValueTask<bool>> SafeShellAutoApprovalRule { get; }
        = context => ValueTask.FromResult(IsSafeShell(context.FunctionCallContent));

    /// <summary>
    /// 文件工具是否免审批：<c>file_access_*</c> 且真实路径落在工作区 / 笔记库 / 额外免审批根内。
    /// 框架的自动放行规则与 <c>ApprovalBroker</c> 的兜底都用它（后者防框架侧规则漏掉）。
    /// </summary>
    /// <param name="config">工作区配置。</param>
    /// <param name="notesRoot">本地笔记库根（可空）。</param>
    /// <param name="call">待审批的工具调用。</param>
    /// <param name="onDenied">未放行时的诊断回调；可空。</param>
    public static bool IsFileAccessApproved(
        WorkspaceConfig config,
        string? notesRoot,
        FunctionCallContent call,
        Action<string>? onDenied = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(call);

        if (!call.Name.StartsWith(FileAccessPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var path = GetArgument(call.Arguments, PathArguments);
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var roots = new[] { config.Root, notesRoot }
            .Concat(ResolveExtraRoots(config))
            .Where(static r => !string.IsNullOrWhiteSpace(r))
            .Select(static r => RealPath.Resolve(r!)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar)
            .ToList();
        var fullPath = FileAccessTools.Resolve(path, FileAccessTools.DefaultDirectory(config));
        // 按真实路径比较：工作区内的符号链接不能指向外部还享受免审批
        var candidate = RealPath.Resolve(fullPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var approved = roots.Any(root => candidate.StartsWith(root, StringComparison.Ordinal));
        if (!approved)
        {
            onDenied?.Invoke(
                $"审批未自动放行：{call.Name} 原始={path} 解析={candidate} 根=[{string.Join(", ", roots)}]");
        }

        return approved;
    }

    /// <summary>终端 / 后台进程命令是否安全到免审批。</summary>
    /// <param name="call">待审批的工具调用。</param>
    public static bool IsSafeShell(FunctionCallContent call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (!string.Equals(call.Name, ShellTool.ToolName, StringComparison.Ordinal)
            && !string.Equals(call.Name, ProcessTool.StartToolName, StringComparison.Ordinal))
        {
            return false;
        }

        return !ShellSafety.IsDangerous(GetArgument(call.Arguments, ["command"]));
    }

    /// <summary>解析 <c>tools.autoApproveRoots</c>：展开 <c>~/</c>，相对路径按工作区根解析。</summary>
    private static IEnumerable<string?> ResolveExtraRoots(WorkspaceConfig config)
    {
        var configured = config.Tools.AutoApproveRoots;
        if (configured is null)
        {
            yield break;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var raw in configured)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var path = raw.Trim();
            if (string.Equals(path, "~", StringComparison.Ordinal))
            {
                yield return home;
            }
            else if (path.StartsWith("~/", StringComparison.Ordinal)
                     || path.StartsWith("~" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                yield return Path.Combine(home, path[2..]);
            }
            else
            {
                yield return Path.IsPathRooted(path) ? path : Path.Combine(config.Root, path);
            }
        }
    }

    /// <summary>按候选参数名取字符串参数（兼容 JsonElement / string）。</summary>
    public static string? GetArgument(IDictionary<string, object?>? arguments, IReadOnlyList<string> names)
    {
        if (arguments is null)
        {
            return null;
        }

        foreach (var name in names)
        {
            if (!arguments.TryGetValue(name, out var raw) || raw is null)
            {
                continue;
            }

            return raw switch
            {
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
                string text => text,
                _ => raw.ToString(),
            };
        }

        return null;
    }
}
