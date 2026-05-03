using System;
using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using MoldingPara.EdgeAgent.Desktop.ViewModels;

namespace MoldingPara.EdgeAgent.Desktop;

/// <summary>
/// Avalonia 视图定位器，实现 ViewModel → View 的自动映射。
/// 遵循 Avalonia MVVM 约定：将 ViewModel 类型名称中的 "ViewModel" 替换为 "View"，
/// 然后通过反射在同一程序集中查找对应的 View 类型并实例化。
/// 例如：QualityViewModel → QualityView，OscilloscopeViewModel → OscilloscopeView。
/// 该类在 App.axaml 中注册为全局 DataTemplate，
/// 使得 ContentControl 等控件能自动根据 DataContext 的类型找到并显示正确的视图。
/// 注意：此类使用反射，发布时如果启用了 AOT 或 IL裁剪（trimming），
/// 需要确保相关 View 类型不被裁剪掉（参见 [RequiresUnreferencedCode] 警告）。
/// </summary>
[RequiresUnreferencedCode(
    "Default implementation of ViewLocator involves reflection which may be trimmed away.",
    Url = "https://docs.avaloniaui.net/docs/concepts/view-locator")]
public class ViewLocator : IDataTemplate
{
    /// <summary>
    /// 根据传入的 ViewModel 对象构建对应的 View 控件实例。
    /// 查找逻辑：将 ViewModel 完整类型名中的 "ViewModel" 替换为 "View"，通过 Type.GetType 查找类型。
    /// 如果找到对应类型则实例化并返回；如果找不到则返回一个显示错误信息的 TextBlock。
    /// </summary>
    /// <param name="param">ViewModel 对象，通常来自控件的 DataContext。</param>
    /// <returns>对应的 View 控件实例；param 为 null 时返回 null；找不到 View 时返回错误提示控件。</returns>
    public Control? Build(object? param)
    {
        if (param is null)
            return null;

        // 将 ViewModel 的完整类型名（含命名空间）中的 "ViewModel" 替换为 "View"
        // 例如：MoldingPara.EdgeAgent.Desktop.ViewModels.QualityViewModel
        //     → MoldingPara.EdgeAgent.Desktop.Views.QualityView
        var name = param.GetType().FullName!.Replace("ViewModel", "View", StringComparison.Ordinal);
        var type = Type.GetType(name);

        if (type != null)
        {
            // 找到对应 View 类型，通过反射创建实例并作为 Control 返回
            return (Control)Activator.CreateInstance(type)!;
        }

        // 找不到对应 View 时显示错误提示，便于开发阶段快速定位缺失的 View 文件
        return new TextBlock { Text = "Not Found: " + name };
    }

    /// <summary>
    /// 判断给定的数据对象是否可以由本 DataTemplate 处理。
    /// 只处理继承自 ViewModelBase 的对象，其他类型的 DataContext 不触发此 DataTemplate。
    /// </summary>
    /// <param name="data">要检查的数据对象（通常为控件的 DataContext）。</param>
    /// <returns>true=可以处理（是 ViewModelBase 的子类），false=不处理。</returns>
    public bool Match(object? data)
    {
        return data is ViewModelBase;
    }
}
