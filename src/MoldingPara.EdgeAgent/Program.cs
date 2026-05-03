using Microsoft.Extensions.Options;
using MoldingPara.Domain.Interfaces;
using MoldingPara.Domain.Services;
using MoldingPara.EdgeAgent.Configuration;
using MoldingPara.EdgeAgent.Pipeline;
using MoldingPara.EdgeAgent.Workers;
using MoldingPara.Infrastructure.Mqtt;

// ── 边缘代理应用程序入口点 ────────────────────────────────────────────────────
// 创建 .NET 通用主机（Generic Host），负责服务生命周期管理、配置和依赖注入。
var builder = Host.CreateApplicationBuilder(args);

// ── 配置节绑定 ───────────────────────────────────────────────────────────────
// 从 appsettings.json 的 "EdgeAgent" 节读取边缘代理配置（AgentId、机器列表、MQTT 地址等）
builder.Services.Configure<EdgeAgentConfig>(
    builder.Configuration.GetSection("EdgeAgent"));

// MQTT 配置从 EdgeAgent 节中读取（复用同一配置节，避免重复配置）
builder.Services.Configure<MqttConfig>(config =>
{
    var agentCfg = builder.Configuration.GetSection("EdgeAgent");
    config.BrokerHost = agentCfg["MqttBrokerHost"] ?? "localhost"; // MQTT Broker 地址
    config.BrokerPort = int.TryParse(agentCfg["MqttBrokerPort"], out int p) ? p : 1883; // MQTT Broker 端口
    // 客户端 ID：格式为 "edge-agent-{代理ID}"，确保多代理环境中 ID 唯一
    config.ClientId = $"edge-agent-{agentCfg["AgentId"] ?? Environment.MachineName}";
});

// ── 领域服务注册（Domain Layer）────────────────────────────────────────────────
// 这些服务是核心业务逻辑，不依赖任何外部框架，注册为单例（整个应用共享一个实例）
builder.Services.AddSingleton<ICavityPressureAnalyzer, CavityPressureAnalyzer>(); // 型腔压力曲线分析器
builder.Services.AddSingleton<ISpcCalculator, SpcCalculator>();                   // SPC 控制图计算器
builder.Services.AddSingleton<IQualityEvaluator, LocalQualityEvaluator>();        // 本地质量评估器

// ── 边缘处理管线注册（Pipeline）────────────────────────────────────────────────
// LocalSpcEngine 需要手动构造（因其需要 SpcWindowSize 这个非 DI 参数）
builder.Services.AddSingleton<LocalSpcEngine>(sp =>
{
    var cfg = sp.GetRequiredService<IOptions<EdgeAgentConfig>>().Value;
    return new LocalSpcEngine(
        sp.GetRequiredService<ISpcCalculator>(),
        cfg.SpcWindowSize,                                           // 滚动窗口大小，来自配置
        sp.GetRequiredService<ILogger<LocalSpcEngine>>());
});
// 注射周期处理管线（质量判定的核心入口）
builder.Services.AddSingleton<CycleProcessor>();

// ── 基础设施层注册（Infrastructure Layer）───────────────────────────────────────
// MQTT 客户端服务（单例，整个应用共享同一个 MQTT 连接）
builder.Services.AddSingleton<IMqttClientService, MqttClientService>();

// ── 后台工作服务注册 ──────────────────────────────────────────────────────────
// EdgeAgentWorker 是主循环，负责 MQTT 连接、事件订阅和心跳发布
builder.Services.AddHostedService<EdgeAgentWorker>();

// ── 日志配置 ──────────────────────────────────────────────────────────────────
// 输出到控制台，便于 systemd 日志或 Docker 日志收集
builder.Logging.AddConsole();

// ── 构建并启动应用 ────────────────────────────────────────────────────────────
var host = builder.Build();
host.Run(); // 启动所有 BackgroundService，阻塞直到收到关闭信号（SIGTERM/Ctrl+C）
