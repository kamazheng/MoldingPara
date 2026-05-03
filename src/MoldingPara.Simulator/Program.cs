using MoldingPara.Simulator.Configuration;
using MoldingPara.Simulator.Workers;

// ============================================================
// MoldingPara.Simulator 程序入口
// ============================================================
// 这是注塑机硬件模拟器的启动入口。
// 模拟器的职责：
//   - 模拟多台虚拟注塑机的生产过程（含真实的压力曲线、工艺参数、故障场景）
//   - 将每模次的压力数据实时流式发布到 MQTT Broker（100Hz，供 HMI 示波器显示）
//   - 将每模次的质量汇总数据发布到 MQTT（供边缘代理进行质量评估和 SPC 计算）
//
// 使用 .NET 通用主机（Generic Host）框架，提供以下能力：
//   - 配置管理：自动读取 appsettings.json（或环境变量）中的 "Simulator" 节点
//   - 依赖注入：通过 IServiceProvider 按需获取 logger 等服务
//   - 生命周期管理：处理 Ctrl+C 信号，优雅停机（发布 Offline 状态后退出）
//   - 日志输出：控制台日志（开发调试用），可扩展为文件/Seq/OpenTelemetry
//
// 程序只注册了一个后台服务 SimulatorOrchestrator，它负责所有虚拟机器的创建和并发运行。
// ============================================================

// 步骤1：创建并配置应用程序构建器（使用 .NET 通用主机）
var builder = Host.CreateApplicationBuilder(args);

// 步骤2：绑定 "Simulator" 配置节点到 SimulatorConfig 类
// 配置来源优先级（低→高）：appsettings.json → appsettings.{环境}.json → 环境变量 → 命令行参数
builder.Services.Configure<SimulatorConfig>(
    builder.Configuration.GetSection("Simulator"));

// 步骤3：注册后台服务（模拟器编排器）
// AddHostedService 会在应用启动后自动调用 SimulatorOrchestrator.ExecuteAsync()
builder.Services.AddHostedService<SimulatorOrchestrator>();

// 步骤4：配置控制台日志输出（方便开发时查看运行状态）
builder.Logging.AddConsole();

// 步骤5：构建并启动主机
// host.Run() 会阻塞，直到收到停止信号（Ctrl+C / SIGTERM / systemctl stop）才返回
var host = builder.Build();
host.Run();
