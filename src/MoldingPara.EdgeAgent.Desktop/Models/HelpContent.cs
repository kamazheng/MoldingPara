namespace MoldingPara.EdgeAgent.Desktop.Models;

/// <summary>
/// 帮助文档中的键值对条目（如"参数名 → 说明"）。
/// 独立为类而非使用 ValueTuple，以便 Avalonia XAML 数据绑定。
/// </summary>
public class HelpKeyValue
{
    /// <summary>键（如参数名、术语名）</summary>
    public string Key { get; init; } = "";

    /// <summary>值（如参数说明、术语解释）</summary>
    public string Value { get; init; } = "";

    /// <summary>方便构造的工厂方法</summary>
    public static HelpKeyValue Of(string key, string value) => new() { Key = key, Value = value };
}

/// <summary>
/// 帮助内容块的类型枚举。
/// 每种类型对应不同的可视化呈现方式（如段落、列表、提示框等）。
/// </summary>
public enum HelpBlockType
{
    /// <summary>普通段落文本</summary>
    Paragraph,
    /// <summary>无序列表（圆点标记）</summary>
    BulletList,
    /// <summary>提示信息框（蓝色边框）</summary>
    Tip,
    /// <summary>警告信息框（橙色边框）</summary>
    Warning,
    /// <summary>键值对表格（参数名-说明）</summary>
    KeyValue,
    /// <summary>水平分隔线</summary>
    Divider,
    /// <summary>子标题（三级标题）</summary>
    SubHeading
}

/// <summary>
/// 帮助内容的最小构建单元。
/// 一个 HelpBlock 代表帮助文档中的一个段落、一个列表、一个提示框等。
/// 根据 Type 的不同，使用不同的字段存储内容。
/// </summary>
public class HelpBlock
{
    /// <summary>内容块类型，决定渲染方式</summary>
    public HelpBlockType Type { get; init; }

    /// <summary>文本内容（用于 Paragraph、Tip、Warning、SubHeading 类型）</summary>
    public string Text { get; init; } = "";

    /// <summary>列表项（用于 BulletList 类型，每个字符串一个列表项）</summary>
    public List<string> Items { get; init; } = new();

    /// <summary>键值对（用于 KeyValue 类型，如"参数名 → 说明"）</summary>
    public List<HelpKeyValue> Pairs { get; init; } = new();
}

/// <summary>
/// 帮助文档的一个章节（如"基本操作"、"图表说明"）。
/// 包含标题和多个内容块。
/// </summary>
public class HelpSection
{
    /// <summary>章节标题（如"基本操作"、"型腔压力曲线解读"）</summary>
    public string Title { get; init; } = "";

    /// <summary>章节内的内容块列表，按顺序渲染</summary>
    public List<HelpBlock> Blocks { get; init; } = new();
}

/// <summary>
/// 一个标签页的完整帮助内容。
/// 包含使用帮助（程序操作说明）和专业知识（注塑工艺知识）两部分。
/// </summary>
public class HelpPage
{
    /// <summary>对应的标签页标题（如"压力示波器"）</summary>
    public string TabTitle { get; init; } = "";

    /// <summary>标签页图标文字（如"📊"）</summary>
    public string Icon { get; init; } = "?";

    /// <summary>功能概述（一句话说明此页面的用途）</summary>
    public string Summary { get; init; } = "";

    /// <summary>使用帮助章节列表（程序操作指南）</summary>
    public List<HelpSection> UsageHelp { get; init; } = new();

    /// <summary>专业知识章节列表（注塑工艺相关知识）</summary>
    public List<HelpSection> ProfessionalKnowledge { get; init; } = new();
}
