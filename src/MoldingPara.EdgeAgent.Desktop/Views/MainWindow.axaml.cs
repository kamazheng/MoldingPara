using Avalonia.Controls;
using Avalonia.Input;
using MoldingPara.EdgeAgent.Desktop.ViewModels;

namespace MoldingPara.EdgeAgent.Desktop.Views;

/// <summary>
/// 主窗口的代码后置文件（Code-Behind）。
/// 主窗口是整个 HMI 应用的根窗口，包含顶部状态栏、标签页导航和右侧帮助面板。
/// 实际的界面布局定义在同名的 MainWindow.axaml 文件中，
/// 业务逻辑全部在 MainWindowViewModel 中处理。
/// 本文件仅包含 Avalonia 必需的构造函数和少量 UI 交互事件处理。
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>
    /// 初始化主窗口，调用 Avalonia 生成的 InitializeComponent() 方法
    /// 加载并解析对应的 MainWindow.axaml 文件，完成控件树的构建和数据绑定的初始化。
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>帮助按钮条点击 → 切换帮助面板展开/收起</summary>
    private void HelpToggle_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.ToggleHelpCommand.Execute(null);
    }

    /// <summary>"使用帮助"章节标题点击 → 切换展开/折叠</summary>
    private void UsageHelp_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.IsUsageHelpExpanded = !vm.IsUsageHelpExpanded;
    }

    /// <summary>"专业知识"章节标题点击 → 切换展开/折叠</summary>
    private void ProKnowledge_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.IsProKnowledgeExpanded = !vm.IsProKnowledgeExpanded;
    }
}
