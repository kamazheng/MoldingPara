using Microsoft.Extensions.Options;
using MoldingPara.Simulator.Configuration;
using MoldingPara.Simulator.Simulation;
using MQTTnet;
using MQTTnet.Client;

namespace MoldingPara.Simulator.Workers;

/// <summary>
/// 模拟器编排器（后台服务）。
/// 作为整个 MoldingPara.Simulator 程序的"总指挥"，负责：
///   1. 读取配置，决定要运行多少台虚拟注塑机（Machines 列表或自动生成默认配置）
///   2. 创建并连接共享的 MQTT 客户端（所有虚拟机器共用一个连接）
///   3. 并发启动所有虚拟机器的模拟循环（每台机器在独立 Task 中运行）
///   4. 监控整体运行，处理停机信号（优雅退出）
///
/// 继承自 BackgroundService（.NET 后台服务基类），由 .NET 通用主机（Generic Host）
/// 在 Program.cs 中注册并生命周期管理。服务启动时调用 ExecuteAsync，停止时通过
/// CancellationToken 通知所有虚拟机器停止运行。
/// </summary>
public class SimulatorOrchestrator : BackgroundService
{
    /// <summary>模拟器全局配置（从 appsettings.json 的 "Simulator" 节点读取）</summary>
    private readonly SimulatorConfig _config;

    /// <summary>日志记录器，记录启动、连接、停机等关键事件</summary>
    private readonly ILogger<SimulatorOrchestrator> _logger;

    /// <summary>
    /// 依赖注入服务容器，用于获取 ILogger&lt;VirtualMachineSimulator&gt; 实例。
    /// 每台虚拟机器需要独立的带类型参数的 logger，因此在运行时按需解析。
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    /// 构造函数（由 .NET DI 容器自动调用）。
    /// </summary>
    /// <param name="config">绑定了 "Simulator" 配置节点的选项对象</param>
    /// <param name="logger">编排器自身的日志记录器</param>
    /// <param name="services">DI 服务容器，用于按需解析各组件</param>
    public SimulatorOrchestrator(
        IOptions<SimulatorConfig> config,
        ILogger<SimulatorOrchestrator> logger,
        IServiceProvider services)
    {
        _config = config.Value;
        _logger = logger;
        _services = services;
    }

    /// <summary>
    /// 后台服务主执行方法（由 .NET 主机在应用启动后自动调用）。
    /// 执行流程：
    ///   1. 连接 MQTT Broker（含自动重连逻辑）
    ///   2. 准备机器配置列表（使用配置文件中的列表，或自动生成默认配置）
    ///   3. 为每台机器创建 VirtualMachineSimulator 实例并并发启动
    ///   4. 等待所有机器任务完成（正常情况下永不返回，直到收到停止信号）
    ///   5. 收到取消信号（Ctrl+C 或 systemctl stop）后优雅退出
    /// </summary>
    /// <param name="stoppingToken">由 .NET 主机在服务停止时触发的取消令牌</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Simulator Orchestrator starting - {Count} machine(s)", _config.Machines.Count);

        // 步骤1：连接共享 MQTT 客户端（所有虚拟机器共用，减少连接数）
        var mqttClient = await ConnectMqttAsync(stoppingToken);

        // 步骤2：确定要运行的机器列表
        // 优先使用配置文件中明确定义的机器；若为空则按 MachineCount 自动生成默认机器
        var machines = _config.Machines.Count > 0
            ? _config.Machines                          // 使用配置文件中的详细定义
            : GenerateDefaultMachines(_config.MachineCount); // 自动生成 N 台默认机器

        _logger.LogInformation("Starting {Count} virtual machines...", machines.Count);

        // 步骤3：为每台机器创建模拟器实例并并发启动
        // 每台机器在独立的 Task 中运行，互不阻塞，实现真正的并发模拟
        var simulatorTasks = machines.Select(machineConfig =>
        {
            var logger = _services.GetRequiredService<ILogger<VirtualMachineSimulator>>();
            var sim = new VirtualMachineSimulator(machineConfig, mqttClient, logger);
            return Task.Run(() => sim.RunAsync(stoppingToken), stoppingToken);
        }).ToList();

        _logger.LogInformation("All {Count} virtual machines running. Press Ctrl+C to stop.", machines.Count);

        // 步骤4：等待所有机器任务（正常运行时永不返回，直到取消）
        try
        {
            await Task.WhenAll(simulatorTasks); // 等待所有虚拟机器任务完成
        }
        catch (OperationCanceledException)
        {
            // 收到停止信号（Ctrl+C 或 systemctl stop），正常退出
            _logger.LogInformation("Simulator shutting down gracefully.");
        }
        catch (Exception ex)
        {
            // 致命错误（如配置错误、内存溢出），记录并向上抛出（触发主机重启）
            _logger.LogError(ex, "Fatal error in simulator orchestrator");
            throw;
        }
    }

    /// <summary>
    /// 创建并连接 MQTT 客户端，带自动重连逻辑。
    /// 连接参数：
    ///   - 服务器：配置文件中的 MqttBrokerHost:MqttBrokerPort
    ///   - 客户端 ID：simulator-{随机 GUID}（避免多实例冲突）
    ///   - 心跳间隔：30 秒（保持连接存活）
    ///   - CleanSession：true（重连后不恢复旧订阅）
    ///
    /// 自动重连机制：订阅 DisconnectedAsync 事件，断连后等待 5s 自动重连，
    /// 直到取消令牌被触发（服务停止）。
    /// </summary>
    /// <param name="ct">取消令牌，服务停止时终止重连尝试</param>
    /// <returns>已成功连接的 IMqttClient 实例</returns>
    private async Task<IMqttClient> ConnectMqttAsync(CancellationToken ct)
    {
        var factory = new MqttFactory();
        var client = factory.CreateMqttClient(); // 创建 MQTTnet 客户端实例

        // 构建 MQTT 连接选项
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(_config.MqttBrokerHost, _config.MqttBrokerPort) // Broker 地址和端口
            .WithClientId($"simulator-{Guid.NewGuid():N}")                  // 唯一客户端 ID
            .WithCleanSession(true)                                          // 干净会话（不保留旧订阅）
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))                  // 心跳间隔 30 秒
            .Build();

        // 注册断连事件处理：自动重连（仅在非主动停止时重连）
        client.DisconnectedAsync += async _ =>
        {
            if (!ct.IsCancellationRequested)
            {
                _logger.LogWarning("MQTT disconnected, reconnecting in 5s...");
                await Task.Delay(5000, ct); // 等待 5 秒后重试（避免频繁重连）
                try
                {
                    await client.ConnectAsync(options, ct); // 尝试重连
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "MQTT reconnect failed"); // 重连失败记录日志，下次断连时再试
                }
            }
        };

        // 首次连接（启动时必须成功，否则直接报错）
        _logger.LogInformation("Connecting to MQTT broker {Host}:{Port}...", _config.MqttBrokerHost, _config.MqttBrokerPort);
        await client.ConnectAsync(options, ct);
        _logger.LogInformation("MQTT connected.");
        return client;
    }

    /// <summary>
    /// 自动生成指定数量的默认注塑机配置。
    /// 当配置文件中 Machines 列表为空时使用，快速启动 N 台不同特征的虚拟机器。
    /// 生成策略（轮转分配，确保多样性）：
    ///   - 材料类型：在 ABS/PP/PA66/PC/POM 中循环（5 种）
    ///   - 生产区域：在 Area-A/B/C/D 中循环（4 个区域）
    ///   - 型腔数：在 1/2/4/8/16 中循环（5 种规模）
    ///   - 周期时间：在 18/22/28/35/45s 中循环（5 种节拍）
    ///   - 每 5 台机器中有 1 台（第 5 台）配置计划故障（短射 + 飞边）
    ///   - 良品率在 97.0% ~ 99.5% 之间随机（模拟不同机器的质量水平差异）
    /// </summary>
    /// <param name="count">要生成的虚拟机器数量</param>
    /// <returns>自动生成的机器配置列表（MachineSimConfig 列表）</returns>
    private static List<MachineSimConfig> GenerateDefaultMachines(int count)
    {
        var materials    = new[] { "ABS", "PP", "PA66", "PC", "POM" };     // 材料类型池
        var areas        = new[] { "Area-A", "Area-B", "Area-C", "Area-D" }; // 生产区域池
        var cavityCounts = new[] { 1, 2, 4, 8, 16 };                       // 型腔数池（件/模）
        var cycleTimes   = new[] { 18.0, 22.0, 28.0, 35.0, 45.0 };         // 周期时间池（秒）

        return Enumerable.Range(1, count).Select(i => new MachineSimConfig
        {
            MachineId   = $"IMM-{i:D3}",                                           // 机器 ID（如 "IMM-001"）
            MachineName = $"Injection Machine {i:D3}",                              // 机器显示名称
            PlantArea   = areas[(i - 1) % areas.Length],                            // 轮转分配区域
            MaterialType = materials[(i - 1) % materials.Length],                   // 轮转分配材料
            CavityCount = cavityCounts[(i - 1) % cavityCounts.Length],              // 轮转分配腔数
            NominalCycleTimeS = cycleTimes[(i - 1) % cycleTimes.Length],            // 轮转分配周期时间（s）
            GoodPartRatePct = 97.0 + new Random(i).NextDouble() * 2.5,             // 随机良品率（97~99.5%）
            MoldId = $"MOLD-{i:D3}",                                               // 模具编号
            NominalInjectionPressureBar = 750 + (i % 5) * 80,                      // 注射压力（Bar，750~1070）
            NominalPackingPressureBar   = 520 + (i % 5) * 60,                      // 保压压力（Bar，520~760）
            NominalCushionMm            = 4.5 + (i % 3),                           // 缓冲垫量（mm，4.5~6.5）
            NominalNozzleTempDegC       = 240 + (i % 4) * 15,                      // 喷嘴温度（°C，240~285）
            NominalMoldTempDegC         = 55 + (i % 3) * 10,                       // 模具温度（°C，55~75）
            EnableDrift = true,                                                      // 所有机器都启用漂移

            // 每 5 台机器中的第 5 台配置两个计划故障：
            //   - 第 50 模次附近出现短射（80% 概率，连续 3 模）
            //   - 第 150 模次附近出现飞边（100% 概率，连续 2 模）
            // 其余机器无计划故障（仅通过良品率随机产生小缺陷）
            ScheduledFaults = i % 5 == 0 ? new List<ScheduledFaultConfig>
            {
                new() { Scenario = "ShortShot", StartShot = 50,  DurationShots = 3, Probability = 0.8 },
                new() { Scenario = "Flash",     StartShot = 150, DurationShots = 2, Probability = 1.0 }
            } : new List<ScheduledFaultConfig>()
        }).ToList();
    }
}
