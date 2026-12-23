using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Shoyee.Desktop.ViewModels.Items;

namespace Shoyee.Desktop.Controls;

/// <summary>
/// 按消息类别选模板：一条消息原来在一个大模板里同时实例化用户 / 助手 / 工具 / 图片等
/// 所有分支的控件，400 条历史消息会堆出上万个不可见控件。现在每行只构造自己需要的那一棵。
/// </summary>
public sealed class ChatMessageTemplateSelector : IDataTemplate
{
    /// <summary>用户气泡模板。</summary>
    public IDataTemplate? UserTemplate { get; set; }

    /// <summary>助手正文与附件模板。</summary>
    public IDataTemplate? AssistantTemplate { get; set; }

    /// <summary>独立图片气泡模板。</summary>
    public IDataTemplate? ImageTemplate { get; set; }

    /// <summary>本地文件气泡模板。</summary>
    public IDataTemplate? FileTemplate { get; set; }

    /// <summary>工具过程行模板。</summary>
    public IDataTemplate? ToolTemplate { get; set; }

    /// <summary>思考过程行模板。</summary>
    public IDataTemplate? ReasoningTemplate { get; set; }

    /// <summary>系统提示行模板。</summary>
    public IDataTemplate? SystemTemplate { get; set; }

    /// <summary>系统注入行模板。</summary>
    public IDataTemplate? SystemInputTemplate { get; set; }

    /// <inheritdoc />
    public bool Match(object? data) => data is ChatMessageItem;

    /// <inheritdoc />
    public Control? Build(object? param)
    {
        if (param is not ChatMessageItem item)
        {
            return null;
        }

        var template = item.Kind switch
        {
            ChatEntryKind.User => UserTemplate,
            ChatEntryKind.Assistant => AssistantTemplate,
            ChatEntryKind.Image => ImageTemplate,
            ChatEntryKind.File => FileTemplate,
            ChatEntryKind.Tool => ToolTemplate,
            ChatEntryKind.Reasoning => ReasoningTemplate,
            ChatEntryKind.System => SystemTemplate,
            ChatEntryKind.SystemInput => SystemInputTemplate,
            _ => AssistantTemplate,
        };

        // 多套一层 ContentControl 是为了让选定模板拿到正确的 DataContext；
        // 相比原来整棵全分支模板，这一层可以忽略不计。
        return new ContentControl
        {
            Content = param,
            ContentTemplate = template,
        };
    }
}
