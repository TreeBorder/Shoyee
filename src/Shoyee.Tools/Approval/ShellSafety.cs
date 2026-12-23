using System.Text.RegularExpressions;

namespace Shoyee.Tools.Approval;

/// <summary>
/// 命令危险性分类——**审批层分类，不是执行拦截**：命中危险模式 → 浮出审批；未命中 → 自动放行直接跑。
/// 宁可误报多问一句，不可漏报放行破坏性命令（模式可绕过不是安全边界，真正的边界是审批在环）。
///
/// 除了整串关键字，<c>rm</c> / <c>chmod</c> / <c>diskutil</c> / <c>launchctl</c> 还会看子命令与参数：
/// 只删临时目录、只加执行位、只读查询这类不再打扰用户。
/// </summary>
public static class ShellSafety
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>整串命中即危险的模式（与参数无关）。</summary>
    private static readonly Regex[] DangerPatterns =
    [
        // 删除/破坏文件系统（rm 单独按参数判断，见 IsSafeRm）
        // 这些词只在命令位（片段开头 / 分隔符之后）才算，避免 echo "---MOUNT---" 之类误报。
        new(@"(?:^|[;&|(\n]\s*)(unlink|shred|truncate)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"(?:^|[;&|(\n]\s*)mkfs(\.\w+)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"(?:^|[;&|(\n]\s*)dd\b[^|;&]*\bof=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@">\s*/dev/(disk|rdisk|sd|nvme|hd)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),

        // 权限/属主/提权（chmod 单独按模式判断，见 IsSafeChmod）
        new(@"\bsudo\b|\bsu\s|\bchown\b|\bchgrp\b|\bchflags\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),

        // 进程与系统管理（只读子命令的 diskutil / launchctl 单独判断；同样要求命令位）
        new(@"(?:^|[;&|(\n]\s*)(kill|killall|pkill|shutdown|reboot|halt|poweroff)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"(?:^|[;&|(\n]\s*)systemctl\b|(?:^|[;&|(\n]\s*)crontab\b[^|;&]*-r", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"(?:^|[;&|(\n]\s*)(mount|umount|mkswap|fdisk|parted|newfs)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),

        // 管道执行远程脚本 / fork 炸弹 / shell 内建 eval
        new(@"(curl|wget|fetch)[^|;&|]*\|\s*(sudo\s+)?(ba|z)?sh\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@":\s*\(\s*\)\s*\{", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"(?:^|[;&|(\n]\s*)eval(?:\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),

        // 不可逆的版本/发布操作（dotnet publish 是本地构建，不算）
        new(@"\bgit\s+(push\b[^|;&]*(--force\b|-f\b)|reset\s+--hard|clean\s+-[a-z]*f)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"\b(npm|pnpm|yarn|cargo|twine)\b[^|;&]*\b(publish|upload)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
        new(@"\bnuget\s+push\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout),
    ];

    private static readonly Regex RmInvocation = new(
        @"(?<![\w-])rm\b([^\n;&|]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex ChmodInvocation = new(
        @"(?:^|[;&|(\n]\s*)chmod\b([^\n;&|]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex DiskutilInvocation = new(
        @"(?:^|[;&|(\n]\s*)diskutil\b([^\n;&|]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex LaunchctlInvocation = new(
        @"(?:^|[;&|(\n]\s*)launchctl\b([^\n;&|]*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex TokenPattern = new(
        "\"([^\"]*)\"|'([^']*)'|(\\S+)", RegexOptions.CultureInvariant, MatchTimeout);

    /// <summary>允许被 <c>rm</c> 的临时目录根（含尾部分隔符；根目录本身不允许删）。</summary>
    private static readonly string[] TempRoots =
    [
        "/tmp/",
        "/private/tmp/",
        "/var/folders/",
        "/private/var/folders/",
    ];

    /// <summary>用户目录下可安全清理的缓存根（相对 home，含尾部分隔符）。</summary>
    private static readonly string[] HomeCacheRoots =
    [
        "Library/Caches/",
        "Library/HTTPStorages/",
    ];

    private static readonly string[] DiskutilReadOnlyVerbs = ["list", "info", "activity"];
    private static readonly string[] LaunchctlReadOnlyVerbs = ["list", "print", "getenv", "limit", "blame"];

    /// <summary>是否危险命令（命中任一危险模式，或 rm/chmod 参数不安全；空命令按危险处理）。</summary>
    public static bool IsDangerous(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return true;
        }

        foreach (var pattern in DangerPatterns)
        {
            if (pattern.IsMatch(command))
            {
                return true;
            }
        }

        if (HasUnsafeRm(command))
        {
            return true;
        }

        foreach (Match invocation in ChmodInvocation.Matches(command))
        {
            if (!IsSafeChmod(invocation.Groups[1].Value))
            {
                return true;
            }
        }

        foreach (Match invocation in DiskutilInvocation.Matches(command))
        {
            if (!HasReadOnlyVerb(invocation.Groups[1].Value, DiskutilReadOnlyVerbs))
            {
                return true;
            }
        }

        foreach (Match invocation in LaunchctlInvocation.Matches(command))
        {
            if (!HasReadOnlyVerb(invocation.Groups[1].Value, LaunchctlReadOnlyVerbs))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 按顺序走一遍命令片段：跟踪 <c>cd</c> 的落点，再判断每处 <c>rm</c> 的目标是否在临时目录。
    /// 这样 <c>cd /tmp &amp;&amp; rm -rf probe</c> 不会再被误判。
    /// </summary>
    private static bool HasUnsafeRm(string command)
    {
        string? workingDirectory = null;
        foreach (var segment in SplitSegments(command))
        {
            var text = segment.Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (TryReadCdTarget(text, workingDirectory, out var next))
            {
                workingDirectory = next;
                continue;
            }

            foreach (Match invocation in RmInvocation.Matches(text))
            {
                if (!IsSafeRm(invocation.Groups[1].Value, workingDirectory))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary><c>rm</c> 的目标是否全在临时目录里（删除临时文件不打扰用户）。</summary>
    private static bool IsSafeRm(string arguments, string? workingDirectory)
    {
        var targets = ReadOperands(arguments);
        return targets.Count > 0 && targets.All(target => IsTempPath(target, workingDirectory));
    }

    /// <summary>识别 <c>cd 目录</c>，返回新的当前目录（未知则 null）。</summary>
    private static bool TryReadCdTarget(string segment, string? workingDirectory, out string? next)
    {
        next = workingDirectory;
        var tokens = ReadTokens(segment);
        if (tokens.Count < 2 || !string.Equals(tokens[0], "cd", StringComparison.Ordinal))
        {
            return false;
        }

        var target = tokens.Skip(1).FirstOrDefault(static t => !t.StartsWith('-'));
        next = target is null
            ? null
            : ResolvePath(target, workingDirectory);
        return true;
    }

    /// <summary>把命令里出现的路径解析成绝对路径（词法层面，不碰磁盘）。</summary>
    private static string? ResolvePath(string path, string? workingDirectory)
    {
        if (path.StartsWith("$TMPDIR/", StringComparison.Ordinal)
            || path.StartsWith("${TMPDIR}/", StringComparison.Ordinal)
            || path.StartsWith("~", StringComparison.Ordinal)
            || path.Contains("$", StringComparison.Ordinal))
        {
            return null;
        }

        if (path.StartsWith('/'))
        {
            return NormalizeLexically(path);
        }

        return workingDirectory is null ? null : NormalizeLexically(workingDirectory.TrimEnd('/') + "/" + path);
    }

    /// <summary>按 <c>;&amp;&amp;|||</c> 与换行拆分命令片段（引号里的分隔符不拆）。</summary>
    private static List<string> SplitSegments(string command)
    {
        var segments = new List<string>();
        var current = new System.Text.StringBuilder();
        char quote = '\0';

        for (var i = 0; i < command.Length; i++)
        {
            var ch = command[i];
            if (quote != '\0')
            {
                current.Append(ch);
                if (ch == quote && (quote != '\'' || i == 0 || command[i - 1] != '\\'))
                {
                    quote = '\0';
                }

                continue;
            }

            if (ch is '\'' or '"')
            {
                quote = ch;
                current.Append(ch);
                continue;
            }

            if (ch is ';' or '\n')
            {
                segments.Add(current.ToString());
                current.Clear();
                continue;
            }

            if (ch is '&' or '|')
            {
                // && / || 两个都当分隔符；单个 & / | 也是
                segments.Add(current.ToString());
                current.Clear();
                if (i + 1 < command.Length && command[i + 1] == ch)
                {
                    i++;
                }

                continue;
            }

            current.Append(ch);
        }

        segments.Add(current.ToString());
        return segments;
    }

    /// <summary><c>chmod</c> 是否只改普通权限位（禁止递归、数字模式、setuid/setgid/sticky）。</summary>
    private static bool IsSafeChmod(string arguments)
    {
        var tokens = ReadTokens(arguments);
        if (tokens.Any(static t => t is "-R" or "--recursive" or "--reference"))
        {
            return false;
        }

        var operands = tokens.Where(static t => !t.StartsWith('-')).ToList();
        if (operands.Count < 2)
        {
            return false;
        }

        // 符号模式：ugoa 若干 + 一个 +-= + rwxX 若干；不接受 s/t 特殊位
        return Regex.IsMatch(operands[0], "^[ugoa]*[+=-][rwxX]+$", RegexOptions.CultureInvariant);
    }

    /// <summary>子命令是否只读（跳过 <c>-flag</c> 取第一个有效词）。</summary>
    private static bool HasReadOnlyVerb(string arguments, string[] allowed)
    {
        var verb = ReadTokens(arguments).FirstOrDefault(static t => !t.StartsWith('-'));
        return verb is not null && allowed.Contains(verb, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>取命令后的操作数（去掉短选项与重定向部分）。</summary>
    private static List<string> ReadOperands(string arguments)
    {
        var operands = new List<string>();
        foreach (var token in ReadTokens(arguments))
        {
            if (token.StartsWith('-'))
            {
                continue;
            }

            // 遇到重定向就停：后面的内容不是被删的目标
            if (token.Contains('>') || token.Contains('<'))
            {
                break;
            }

            operands.Add(token);
        }

        return operands;
    }

    /// <summary>按空白拆分，保留引号内内容（引号本身不作为 token 一部分）。</summary>
    private static List<string> ReadTokens(string text)
    {
        var tokens = new List<string>();
        foreach (Match match in TokenPattern.Matches(text))
        {
            tokens.Add(match.Groups[1].Success
                ? match.Groups[1].Value
                : match.Groups[2].Success
                    ? match.Groups[2].Value
                    : match.Groups[3].Value);
        }

        return tokens;
    }

    /// <summary>
    /// 是否在可安全删除的目录内：临时目录、<c>$TMPDIR</c>、用户缓存（Caches / HTTPStorages）。
    /// 相对路径按当前 <c>cd</c> 解析；这些根本身不允许整个删掉。
    /// </summary>
    private static bool IsTempPath(string path, string? workingDirectory)
    {
        if (path.StartsWith("$TMPDIR/", StringComparison.Ordinal)
            || path.StartsWith("${TMPDIR}/", StringComparison.Ordinal))
        {
            return true;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            path = path
                .Replace("${HOME}/", home + "/", StringComparison.Ordinal)
                .Replace("$HOME/", home + "/", StringComparison.Ordinal);
            if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
            {
                path = home + path[1..];
            }
        }

        if (path.Contains("$", StringComparison.Ordinal))
        {
            return false;
        }

        if (!path.StartsWith('/'))
        {
            if (workingDirectory is null)
            {
                return false;
            }

            path = workingDirectory.TrimEnd('/') + "/" + path;
        }

        var normalized = NormalizeLexically(path);
        foreach (var root in TempRoots)
        {
            if (normalized.Length > root.Length && normalized.StartsWith(root, StringComparison.Ordinal))
            {
                return true;
            }
        }

        if (!string.IsNullOrEmpty(home))
        {
            foreach (var suffix in HomeCacheRoots)
            {
                var root = NormalizeLexically(home.TrimEnd('/') + "/" + suffix).TrimEnd('/') + "/";
                if (normalized.Length > root.Length && normalized.StartsWith(root, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>词法归一化 <c>.</c> / <c>..</c>（不碰磁盘，只做字符串判断）。</summary>
    private static string NormalizeLexically(string path)
    {
        var stack = new List<string>();
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                continue;
            }

            stack.Add(part);
        }

        return "/" + string.Join('/', stack);
    }
}
