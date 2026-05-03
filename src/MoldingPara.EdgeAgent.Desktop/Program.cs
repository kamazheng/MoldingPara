using Avalonia;
using System;

namespace MoldingPara.EdgeAgent.Desktop;

/// <summary>
/// 应用程序入口类，包含 .NET 程序的主入口点 Main 方法。
/// 负责通过 Avalonia 的 AppBuilder 配置并启动桌面应用程序。
/// 注意：在 AppMain（即 Main 方法执行之前）不得调用任何 Avalonia API、
/// 第三方 UI 库或依赖 SynchronizationContext 的代码，
/// 因为 Avalonia 框架此时尚未完成初始化。
/// </summary>
sealed class Program
{
    /// <summary>
    /// .NET 程序主入口点。
    /// [STAThread] 特性确保主线程以单线程单元（STA）模式运行，
    /// 这是 Windows 下 UI 框架（包括 Avalonia）的标准要求。
    /// 调用 BuildAvaloniaApp().StartWithClassicDesktopLifetime(args) 启动 Avalonia 应用，
    /// 该调用会阻塞直到主窗口关闭，然后正常退出程序。
    /// </summary>
    /// <param name="args">命令行参数，透传给 Avalonia 框架（支持 --screen、--size 等调试参数）。</param>
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    /// <summary>
    /// 构建并返回 Avalonia 应用配置对象（AppBuilder）。
    /// 此方法不仅在程序启动时调用，Avalonia 可视化设计器（Design Preview）也会调用此方法，
    /// 因此不要在此方法中添加业务逻辑或启动后台服务。
    /// 配置说明：
    ///   Configure&lt;App&gt;()        — 指定根应用类（App.axaml.cs）
    ///   UsePlatformDetect()      — 自动检测并使用当前平台（Windows/macOS/Linux）的原生渲染后端
    ///   WithInterFont()          — 注册 Inter 字体作为全局默认 UI 字体
    ///   LogToTrace()             — 将 Avalonia 内部日志输出到 System.Diagnostics.Trace（调试时可见）
    /// </summary>
    /// <returns>配置好的 AppBuilder 实例，供 Main 方法调用 StartWithClassicDesktopLifetime。</returns>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
