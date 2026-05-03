using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data.Core;
using Avalonia.Data.Core.Plugins;
using System.Linq;
using Avalonia.Markup.Xaml;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using MoldingPara.EdgeAgent.Desktop.ViewModels;
using MoldingPara.EdgeAgent.Desktop.Views;
using SkiaSharp;

namespace MoldingPara.EdgeAgent.Desktop;

/// <summary>
/// Avalonia 应用程序入口类，对应 App.axaml 的代码后置文件。
/// 负责：
///   1. 加载 App.axaml（全局样式、资源字典、ViewLocator DataTemplate）
///   2. 配置 LiveCharts 全局字体，确保中文在图表中正常显示
///   3. 在框架初始化完成后创建主窗口并设置 DataContext
///   4. 禁用 Avalonia 内置的 DataAnnotations 验证插件（避免与 CommunityToolkit 双重验证）
/// </summary>
public partial class App : Application
{
    /// <summary>
    /// Avalonia 框架调用此方法加载 XAML 资源，并执行 LiveCharts 字体配置。
    /// 必须在 OnFrameworkInitializationCompleted 之前完成，否则图表首次渲染时可能出现字体回退乱码。
    /// </summary>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ConfigureLiveChartsFonts();
    }

    /// <summary>
    /// 配置 LiveCharts 全局字体，使中文（CJK）字符在图表标签、图例、工具提示中正常显示。
    /// SkiaSharp 默认不会自动选择支持中文的字体，必须手动指定。
    /// 按优先级尝试 macOS / Windows / Linux 常见中文字体，找到第一个可用的即设置。
    /// </summary>
    private static void ConfigureLiveChartsFonts()
    {
        // macOS、Windows、Linux 三平台常见中文字体，按优先级排列
        string[] candidates =
        {
            // macOS 系统自带中文字体
            "PingFang SC", "Hiragino Sans GB", "STHeiti",
            // Windows 系统自带中文字体
            "Microsoft YaHei", "SimHei",
            // Linux 常见中文字体
            "Noto Sans CJK SC", "WenQuanYi Micro Hei", "Source Han Sans CN",
            "Droid Sans Fallback",
            // 通用后备
            "sans-serif"
        };

        SKTypeface? cjkTypeface = null;
        foreach (var name in candidates)
        {
            var tf = SKTypeface.FromFamilyName(name,
                SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
            // SkiaSharp 在找不到指定字体时会返回默认字体（FamilyName 不同）
            // 只有 FamilyName 匹配时才说明真正找到了该字体
            if (tf != null && tf.FamilyName.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                cjkTypeface = tf;
                break;
            }
        }

        // 如果没有精确匹配，使用第一个可用字体作为后备
        cjkTypeface ??= SKTypeface.FromFamilyName("sans-serif");

        if (cjkTypeface != null)
            LiveCharts.Configure(config => config.HasGlobalSKTypeface(cjkTypeface));
    }

    /// <summary>
    /// Avalonia 框架初始化完成后的回调，在此创建主窗口并启动应用。
    /// 仅在经典桌面生命周期（IClassicDesktopStyleApplicationLifetime）下创建主窗口，
    /// 确保代码在移植到其他平台（如移动端）时不会出现意外行为。
    /// </summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 禁用 Avalonia 内置的 DataAnnotations 验证，避免与 CommunityToolkit.Mvvm 产生双重验证冲突
            // 详情参见：https://docs.avaloniaui.net/docs/guides/development-guides/data-validation#manage-validationplugins
            DisableAvaloniaDataAnnotationValidation();
            desktop.MainWindow = new MainWindow
            {
                // 创建主窗口视图模型作为 DataContext，触发整个应用初始化链
                DataContext = new MainWindowViewModel(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// 从 Avalonia 的数据验证插件列表中移除 DataAnnotationsValidationPlugin，
    /// 防止 CommunityToolkit.Mvvm 和 Avalonia 两套验证机制同时工作导致重复校验或提示冲突。
    /// </summary>
    private void DisableAvaloniaDataAnnotationValidation()
    {
        // 找出所有 DataAnnotations 验证插件实例
        var dataValidationPluginsToRemove =
            BindingPlugins.DataValidators.OfType<DataAnnotationsValidationPlugin>().ToArray();

        // 逐一从插件列表中移除
        foreach (var plugin in dataValidationPluginsToRemove)
        {
            BindingPlugins.DataValidators.Remove(plugin);
        }
    }
}
