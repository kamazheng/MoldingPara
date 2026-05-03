using System.Text.Json;
using MoldingPara.Shared.Messages;
using MoldingPara.Simulator.Configuration;
using MQTTnet;
using MQTTnet.Client;

namespace MoldingPara.Simulator.Simulation;

/// <summary>
/// 虚拟注塑机模拟器（单台机器）。
/// 这是整个模拟器的核心类，负责模拟一台真实注塑机的完整生产行为：
///   1. 按照配置的周期时间连续循环执行注塑模次
///   2. 每模次生成含随机噪声和漂移偏差的实际工艺参数
///   3. 为每个型腔生成物理真实的模腔压力曲线
///   4. 将压力数据以 100Hz 实时流式推送（用于 HMI 示波器显示）
///   5. 模次结束后发布包含质量判定结果的汇总消息
///   6. 支持计划故障注入，用于测试边缘代理的故障识别能力
///
/// 每台机器实例独立运行（在单独的 Task 中），多台机器并发运行互不干扰。
/// 所有 MQTT 发布共享同一个 IMqttClient 连接（由 SimulatorOrchestrator 创建并传入）。
/// </summary>
public class VirtualMachineSimulator
{
    /// <summary>本机器的模拟配置（材料、腔数、标称参数、故障计划等）</summary>
    private readonly MachineSimConfig _config;

    /// <summary>模腔压力曲线生成器，每台机器独立实例（各自的随机种子）</summary>
    private readonly CavityPressureGenerator _pressureGen;

    /// <summary>机器工艺参数生成器，负责给基准参数叠加噪声、漂移和故障偏差</summary>
    private readonly MachineParameterGenerator _paramGen;

    /// <summary>故障注入器，根据预定计划在指定模次触发故障场景</summary>
    private readonly FaultInjector _faultInjector;

    /// <summary>MQTT 客户端，用于向 Broker 发布压力流数据和模次汇总消息</summary>
    private readonly IMqttClient _mqttClient;

    /// <summary>日志记录器，记录启动、模次统计、错误等信息</summary>
    private readonly ILogger<VirtualMachineSimulator> _logger;

    /// <summary>已完成的模次计数器（从 1 开始，机器重启归零）</summary>
    private int _shotCount = 0;

    /// <summary>当前累积的工艺参数漂移状态（缓冲垫、压力、温度、周期时间的偏移量）</summary>
    private readonly DriftState _drift = new();

    /// <summary>基准工艺参数设定值（不含噪声和漂移的理想值，从配置文件读取）</summary>
    private readonly MachineSetpoints _baseSetpoints;

    /// <summary>基准压力曲线形状参数（决定曲线的峰值、保压、时间常数等特征）</summary>
    private readonly CavityPressureProfile _basePressureProfile;

    /// <summary>
    /// 当前正在进行的压力实时流式传输任务。
    /// 下一个模次开始前必须等待这个任务完成（await _streamingTask），
    /// 以确保压力流与模次时序同步，不会有两个模次的数据交叠发送。
    /// </summary>
    private Task _streamingTask = Task.CompletedTask;

    /// <summary>
    /// 构造函数，初始化虚拟机器的所有依赖组件。
    /// 每台机器使用基于 MachineId 哈希的独立随机种子，确保多台机器产生不同但可复现的数据。
    /// </summary>
    /// <param name="config">该机器的模拟配置</param>
    /// <param name="mqttClient">已连接的 MQTT 客户端（共享实例）</param>
    /// <param name="logger">日志记录器</param>
    public VirtualMachineSimulator(
        MachineSimConfig config,
        IMqttClient mqttClient,
        ILogger<VirtualMachineSimulator> logger)
    {
        _config = config;
        _mqttClient = mqttClient;
        _logger = logger;

        // 使用机器 ID 的哈希值作为随机种子，保证每台机器的随机序列唯一且可复现
        int seed = config.MachineId.GetHashCode();
        _pressureGen = new CavityPressureGenerator(seed);
        _paramGen = new MachineParameterGenerator(seed + 1);       // 参数生成器用不同偏移种子
        _faultInjector = new FaultInjector(seed + 2);              // 故障注入器再偏移

        // 加载计划故障配置（哪些模次触发什么故障）
        _faultInjector.LoadSchedule(config.ScheduledFaults);

        // 根据配置创建基准工艺参数和压力曲线参数
        _baseSetpoints = CreateBaseSetpoints(config);
        _basePressureProfile = CreatePressureProfile(config);

        // 初始化传感器配置：如果用户未配置，默认每腔一个近浇口传感器
        _sensorConfigs = config.SensorsPerCavity.Count > 0
            ? config.SensorsPerCavity
            : new List<Configuration.SensorConfig>
            {
                new() { Position = "NearGate", SensorIndex = 1, PressureAttenuationFactor = 1.0f, DelayMs = 0f }
            };
    }

    /// <summary>
    /// 启动该虚拟机器的持续生产循环（异步长期运行方法）。
    /// 循环逻辑：
    ///   1. 等待上一个压力流传输完成
    ///   2. 执行一次完整模次（生成数据 → 流式推送 → 发布汇总）
    ///   3. 短暂等待 500ms（模拟机器间隙）
    ///   4. 重复，直到收到取消信号（Ctrl+C 或服务停止）
    /// 异常处理：单次模次出错不停机，延迟 2s 后继续运行（增强健壮性）。
    /// </summary>
    /// <param name="ct">取消令牌，收到取消信号后优雅退出并发布 Offline 状态</param>
    public async Task RunAsync(CancellationToken ct)
    {
        _logger.LogInformation("Starting simulator for machine {MachineId} - {CavityCount} cavities, material {Material}",
            _config.MachineId, _config.CavityCount, _config.MaterialType);

        // 发布初始在线状态（retain=true，Broker 会保存最新状态供新订阅者接收）
        await PublishStatusAsync("Running");

        while (!ct.IsCancellationRequested)
        {
            try
            {
                // 等待上一模次的压力流传输完成，避免两模次数据交叠
                await _streamingTask;

                await RunOneCycleAsync(ct);

                // 模次间隔 500ms（压力流本身已覆盖完整周期时间，此处仅为安全间隔）
                await Task.Delay(500, ct);
            }
            catch (OperationCanceledException) { break; } // 收到取消信号，正常退出
            catch (Exception ex)
            {
                // 单次模次异常不停机，记录错误后等待 2s 继续
                _logger.LogError(ex, "Error in machine {MachineId} cycle", _config.MachineId);
                await Task.Delay(2000, ct);
            }
        }

        // 服务停止时发布离线状态
        await PublishStatusAsync("Offline");
    }

    /// <summary>
    /// 每个型腔内的传感器配置列表（运行时确定）。
    /// 如果用户未配置 SensorsPerCavity，默认每腔一个 NearGate 传感器。
    /// </summary>
    private readonly List<Configuration.SensorConfig> _sensorConfigs;

    /// <summary>
    /// 执行一次完整的注塑模次（核心方法）。
    /// 完整流程：
    ///   1. 递增模次计数，记录起始时间
    ///   2. 更新参数漂移状态
    ///   3. 通过故障注入器检查本模次是否触发计划故障
    ///   4. 随机决定本模次是否触发轻微故障（按良品率概率）
    ///   5. 生成含噪声和漂移的实际工艺参数
    ///   6. 为每个型腔的每个传感器生成压力曲线
    ///   7. 构建原始模次汇总消息（不含质量判定——质量判定由 EdgeAgent 负责）
    ///   8. 异步启动所有型腔所有传感器的实时压力流传输
    ///   9. 等待流传输结束后发布模次汇总
    ///   10. 每 10 模次发布一次心跳，每 50 模次记录一次进度日志
    /// </summary>
    /// <param name="ct">取消令牌</param>
    private async Task RunOneCycleAsync(CancellationToken ct)
    {
        _shotCount++;
        var cycleStart = DateTimeOffset.UtcNow;
        long cycleId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + _shotCount; // 唯一模次 ID

        // 步骤1：更新工艺参数漂移（缓慢累积，模拟机器老化）
        UpdateDrift();

        // 步骤2：检查本模次是否命中计划故障窗口
        var faultState = _faultInjector.GetFaultStateForShot(_shotCount);

        // 步骤3：判断本模次是否触发轻微故障（无计划故障时按配置良品率随机决定）
        bool isGoodShot = faultState.IsActive
            ? false  // 有计划故障时必产生异常数据
            : new Random().NextDouble() * 100 < _config.GoodPartRatePct;

        // 步骤4：如果不是良品但也没有具体故障，注入"小缺陷"故障（轻微压力不足）
        // 注意：这只影响生成的原始数据形状，不做质量判定——判定由 EdgeAgent 负责
        if (!isGoodShot && !faultState.IsActive)
            faultState = new FaultState { Scenario = "MinorDefect", IsActive = true, PressureMultiplier = 0.88f };

        // 步骤5：生成含噪声、漂移、故障影响的实际工艺参数
        var actuals = _paramGen.Generate(_baseSetpoints, _drift, faultState, _config.MaterialType);

        // 步骤6：为每个型腔的每个传感器生成压力曲线（多腔 × 多传感器）
        var cavityCurves = new List<SimulatedCavityCurve>();
        for (int c = 1; c <= _config.CavityCount; c++)
        {
            foreach (var sensor in _sensorConfigs)
            {
                // 生成基础曲线，然后按传感器位置应用衰减和延迟
                var curve = _pressureGen.Generate(_basePressureProfile, c, faultState);
                curve.SensorPosition = sensor.Position;
                curve.SensorIndex = sensor.SensorIndex;

                // 远浇口传感器：压力衰减 + 到达延迟
                if (sensor.PressureAttenuationFactor < 1.0f || sensor.DelayMs > 0)
                    ApplySensorAttenuation(curve, sensor);

                cavityCurves.Add(curve);
            }
        }

        double cycleTime = _config.NominalCycleTimeS + _drift.CycleTimeDriftS; // 实际周期时间（含漂移）
        var cycleEnd = cycleStart.AddSeconds(cycleTime);

        // 步骤7：构建原始模次汇总消息（不含质量判定——质量由 EdgeAgent 负责）
        var message = BuildRawCycleMessage(cycleId, cycleStart, cycleEnd, cycleTime, actuals, cavityCurves);

        // 步骤8：并发启动所有型腔所有传感器的实时压力流 + 机器参数流（同步传输，模拟 100Hz 实时数据）
        var streamingTasks = new List<Task>();
        // 型腔压力流
        streamingTasks.AddRange(cavityCurves.Select(c => StreamOneCavityAsync(c, cycleId, ct)));
        // 机器级参数流（注射压力、注射速度、螺杆位置）
        streamingTasks.AddRange(GenerateMachineParamStreams(cycleId, cycleTime, actuals, cavityCurves, ct));
        _streamingTask = Task.WhenAll(streamingTasks);

        // 步骤9：等待压力流结束后发布原始模次汇总
        _ = WaitThenPublishCycleAsync(message, ct);

        // 步骤10：每 10 模次发布心跳（供边缘代理监控连接存活）
        if (_shotCount % 10 == 0)
            await PublishHeartbeatAsync(ct);

        // 每 50 模次记录一次进度日志（避免日志过多）
        if (_shotCount % 50 == 0)
            _logger.LogInformation("Machine {MachineId}: Shot {Shot}, Fault={Fault}",
                _config.MachineId, _shotCount, faultState.Scenario);
    }

    /// <summary>
    /// 对远浇口或中部传感器的压力曲线应用衰减和延迟效果。
    /// 物理原理：熔体从浇口流向型腔末端时，沿途摩擦导致压力损失（衰减），
    /// 同时因流动需要时间导致压力到达延迟。
    /// </summary>
    /// <param name="curve">待修改的压力曲线</param>
    /// <param name="sensor">传感器配置（含衰减系数和延迟时间）</param>
    private static void ApplySensorAttenuation(SimulatedCavityCurve curve, Configuration.SensorConfig sensor)
    {
        float factor = sensor.PressureAttenuationFactor;
        int delaySamples = (int)(sensor.DelayMs / (1000f / 1000f)); // 1000Hz 采样率下的延迟采样点数

        if (delaySamples > 0 && delaySamples < curve.PressureBar.Length)
        {
            // 向后移位模拟延迟：前 delaySamples 个点设为 0，后面的点从原始曲线平移过来
            var shifted = new float[curve.PressureBar.Length];
            Array.Copy(curve.PressureBar, 0, shifted, delaySamples, curve.PressureBar.Length - delaySamples);
            curve.PressureBar = shifted;
        }

        // 应用压力衰减（远离浇口压力更低）
        if (factor < 1.0f)
        {
            for (int i = 0; i < curve.PressureBar.Length; i++)
                curve.PressureBar[i] *= factor;
        }

        // 重新计算特征值
        curve.PeakPressureBar *= factor;
        curve.FillPhaseAucBarMs *= factor;
        curve.PackingPhaseAucBarMs *= factor;
        curve.AreaUnderCurveBarMs *= factor;
        if (sensor.DelayMs > 0)
            curve.TimeToPeakMs += sensor.DelayMs;
    }

    /// <summary>
    /// 构建原始模次汇总 MQTT 消息（匿名对象，将被序列化为 JSON）。
    ///
    /// 【关注点分离】此消息只包含"事实"（原始工艺参数 + 型腔压力特征），
    /// 不包含任何"判断"（质量结果、分拣仓位、违规列表）。
    /// 质量判定由下游的 EdgeAgent 负责，实现数据采集与质量决策的完全解耦。
    ///
    /// 这个设计使得从模拟器切换到真实硬件 DAQ 时，只需替换数据源，
    /// EdgeAgent 的质量评估逻辑完全不受影响。
    ///
    /// MQTT 主题：molding/{MachineId}/cycle/raw
    /// </summary>
    /// <param name="cycleId">模次唯一 ID</param>
    /// <param name="start">模次开始时间（UTC）</param>
    /// <param name="end">模次结束时间（UTC）</param>
    /// <param name="cycleTime">实际周期时间（秒）</param>
    /// <param name="actuals">实际工艺参数</param>
    /// <param name="curves">各型腔各传感器的压力曲线及特征值</param>
    /// <returns>包含原始模次信息的匿名对象（待 JSON 序列化）</returns>
    private object BuildRawCycleMessage(long cycleId, DateTimeOffset start, DateTimeOffset end, double cycleTime,
        MachineSetpoints actuals, List<SimulatedCavityCurve> curves)
    {
        return new
        {
            MessageId = Guid.NewGuid().ToString(),          // 消息唯一 ID（防重复处理）
            MachineId = _config.MachineId,                  // 机器 ID
            CycleId = cycleId,                              // 模次 ID
            CycleNumber = _shotCount,                       // 累计模次编号
            CycleStartTime = start,                         // 模次开始时间（UTC）
            CycleEndTime = end,                             // 模次结束时间（UTC）
            CycleTimeSeconds = cycleTime,                   // 实际周期时间（秒）
            MoldId = _config.MoldId,                        // 模具编号
            ShiftId = GetCurrentShift(),                    // 当前班次（白班/中班/夜班）
            // ── 注射工艺实际值（原始测量数据，不含任何判断）──────────────────────────
            InjectionPressureBar = actuals.InjectionPressureBar,   // 注射压力（Bar）
            InjectionSpeedMmS = actuals.InjectionSpeedMmS,         // 注射速度（mm/s）
            PackingPressureBar = actuals.PackingPressureBar,        // 保压压力（Bar）
            PackingTimeS = actuals.PackingTimeS,                    // 保压时间（s）
            CoolingTimeS = actuals.CoolingTimeS,                    // 冷却时间（s）
            CushionMm = actuals.CushionMm,                          // 缓冲垫量（mm）
            NozzleTempDegC = actuals.NozzleTempDegC,                // 喷嘴温度（°C）
            MoldTempFixedDegC = actuals.MoldTempFixedDegC,          // 定模温度（°C）
            MoldTempMovingDegC = actuals.MoldTempMovingDegC,        // 动模温度（°C）
            ShotWeightG = actuals.ShotWeightG,                      // 注射量（g）
            // ── 各型腔各传感器的特征值数组 ──────────────────────────────────────────
            // 多穴多传感器：每个型腔可有多个传感器（近浇口、远浇口等），
            // 因此数组长度 = CavityCount × SensorsPerCavity
            CavityFeatures = curves.Select(c => new
            {
                c.CavityNumber,           // 型腔编号
                c.SensorPosition,         // 传感器位置（NearGate/FarGate/Center/Runner）
                c.SensorIndex,            // 传感器序号
                c.PeakPressureBar,        // 峰值压力（Bar）
                c.TimeToPeakMs,           // 到峰时间（ms）
                c.AreaUnderCurveBarMs,    // 总曲线面积（Bar·ms）
                c.FillTimeMs,             // 充填时间（ms）
                c.GateFreezingTimeMs,     // 浇口冻结时间（ms）
                c.FillPhaseAucBarMs,      // 充填段面积（Bar·ms）
                c.PackingPhaseAucBarMs    // 保压段面积（Bar·ms）
            }).ToArray(),
            PublishedAt = DateTimeOffset.UtcNow, // 消息发布时间（UTC）
            IsSimulated = true                    // 标记为模拟数据（区别于真实机器数据）
        };
    }

    /// <summary>
    /// 将原始模次汇总消息序列化为 JSON 并发布到 MQTT 的 cycle/raw 主题。
    /// 使用 AtLeastOnce（QoS 1）确保消息至少送达一次。
    /// 注意：发布到 cycle/raw 而非 cycle/completed，因为此消息不含质量判定。
    /// </summary>
    /// <param name="message">由 BuildRawCycleMessage() 构建的匿名对象</param>
    /// <param name="ct">取消令牌</param>
    private async Task PublishCycleAsync(object message, CancellationToken ct)
    {
        string topic = MqttTopics.CycleRaw(_config.MachineId);
        string json = JsonSerializer.Serialize(message);
        await PublishAsync(topic, json, retain: false, qos: MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, ct);
    }

    /// <summary>
    /// 将单个型腔的压力曲线以实时速率流式发布到 MQTT。
    /// 实现原理（模拟 100Hz 实时传感器输出）：
    ///   - 原始曲线为 1000Hz 采样，每 10 个点取 1 个（降采样至 100Hz）
    ///   - 每次发布 10 个点（覆盖 100ms 的数据），每 100ms 发布一次
    ///   - 因此传输速率 = 现实时间的 1:1，完整模次数据需要与周期时间等长的时间传输
    ///   - 每个消息块包含真实时间戳（ms）和当前所处阶段名称（用于 HMI 阶段标注）
    ///
    /// MQTT 主题：molding/{MachineId}/cavity/pressure/live
    /// 使用 AtMostOnce（QoS 0）减少延迟，压力流对偶发丢包不敏感。
    /// </summary>
    /// <param name="curve">已生成的型腔压力曲线（全采样率）</param>
    /// <param name="cycleId">当前模次 ID，用于客户端将数据块关联到正确模次</param>
    /// <param name="ct">取消令牌</param>
    private async Task StreamOneCavityAsync(SimulatedCavityCurve curve, long cycleId, CancellationToken ct)
    {
        const int downsampleFactor = 10;  // 降采样系数：1000Hz → 100Hz
        const int chunkSize  = 10;        // 每次 MQTT 消息包含 10 个采样点（= 100ms 的数据）
        const int intervalMs = 100;       // 每次发布间隔（毫秒），保持 1:1 实时速率

        // 降采样：每隔 10 个原始点取 1 个，同时保留时间戳和压力值
        int srcLen = curve.PressureBar.Length;
        var pts = new List<(float timeMs, double pressure)>();
        for (int i = 0; i < srcLen; i += downsampleFactor)
        {
            // 保留一位小数减少 JSON 大小（100Hz × 28.5s = 2850 个点）
            pts.Add((curve.TimestampsMs[i], Math.Round(curve.PressureBar[i], 1)));
        }

        // 构建阶段时间线，用于为每个数据块标注当前所处的工艺阶段
        var phases = InjectionCyclePhases.BuildPhases(
            _config.NominalCycleTimeS, _basePressureProfile.FillTimeS,
            _basePressureProfile.PackingTimeS, _basePressureProfile.CoolingTauS);

        string topic = MqttTopics.CavityPressureLive(_config.MachineId);
        int totalChunks = (int)Math.Ceiling(pts.Count / (double)chunkSize); // 总块数

        // 逐块发布数据，每块间隔 100ms（实现 1:1 实时模拟）
        for (int ci = 0; ci < totalChunks && !ct.IsCancellationRequested; ci++)
        {
            // 取当前块的数据点
            var chunkData = pts.Skip(ci * chunkSize).Take(chunkSize).ToList();
            var pressures = chunkData.Select(p => p.pressure).ToArray();   // 压力数组（Bar）
            var timeOffsets = chunkData.Select(p => p.timeMs).ToArray();   // 时间戳数组（ms）

            // 根据本块最后一个点的时间确定当前所处阶段名称
            float currentTimeMs = chunkData.Last().timeMs;
            string phase = phases.LastOrDefault(p => currentTimeMs >= p.StartMs)?.Name ?? "Idle";

            // 构建并发布数据块消息（含传感器位置信息，支持多穴多传感器）
            string json = JsonSerializer.Serialize(new
            {
                Cavity         = curve.CavityNumber,    // 型腔编号
                SensorPosition = curve.SensorPosition,  // 传感器位置（NearGate/FarGate/Center/Runner）
                SensorIndex    = curve.SensorIndex,     // 传感器序号
                CycleId        = cycleId,               // 所属模次 ID
                ChunkIndex     = ci,                    // 当前块序号（从 0 开始）
                IsFirst        = ci == 0,               // 是否为首块（客户端可用于清空历史曲线）
                IsLast         = ci == totalChunks - 1,  // 是否为末块（客户端可用于触发特征提取）
                Pressures      = pressures,             // 压力数据（Bar，保留 1 位小数）
                TimeOffsets    = timeOffsets,            // 对应时间戳（ms，从周期开始算）
                Phase          = phase,                 // 当前工艺阶段名称（用于 HMI 阶段颜色标注）
                Timestamp      = DateTimeOffset.UtcNow  // 服务器发布时间（UTC）
            });

            await PublishAsync(topic, json, retain: false,
                MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce, ct);

            // 非最后一块时，等待 100ms 再发送下一块（保持 1:1 实时速率）
            if (!isLast(ci, totalChunks))
                await Task.Delay(intervalMs, ct);
        }

        // 本地静态方法：判断是否为最后一块（提升可读性）
        static bool isLast(int ci, int total) => ci == total - 1;
    }

    /// <summary>
    /// 生成机器级工艺参数的实时流任务列表。
    /// 参照真实注塑机的传感器输出，从已生成的型腔压力曲线和工艺参数合成以下时间序列：
    ///   - 注射压力（Bar）：喷嘴/液压侧压力，≈ 型腔平均压力 × 1.3（含流道损失）
    ///   - 注射速度（mm/s）：螺杆前进速率，注射阶段恒定，保压后降至零
    /// 这些参数在示波器中作为独立通道与型腔压力纵向对齐，共享同一时间轴。
    /// </summary>
    /// <param name="cycleId">当前模次ID</param>
    /// <param name="cycleTimeS">实际周期时间（秒）</param>
    /// <param name="actuals">实际工艺参数设定值</param>
    /// <param name="cavityCurves">已生成的各型腔压力曲线</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>每个参数一个流式传输 Task</returns>
    private List<Task> GenerateMachineParamStreams(long cycleId, double cycleTimeS,
        MachineSetpoints actuals, List<SimulatedCavityCurve> cavityCurves, CancellationToken ct)
    {
        var tasks = new List<Task>();
        if (cavityCurves.Count == 0) return tasks;

        // 取第一个型腔近浇口传感器的时间轴作为基准（所有参数共用同一时间基准）
        var refCurve = cavityCurves.First(c => c.SensorIndex <= 1);
        float[] timestamps = refCurve.TimestampsMs;
        int n = timestamps.Length;

        // 构建阶段时间线，用于判定各时间点所处的工艺阶段
        var phases = InjectionCyclePhases.BuildPhases(
            _config.NominalCycleTimeS, _basePressureProfile.FillTimeS,
            _basePressureProfile.PackingTimeS, _basePressureProfile.CoolingTauS);

        // ── 注射压力曲线：喷嘴侧压力 ≈ 型腔平均压力 × 流道放大系数 ──
        // 物理原理：熔体从喷嘴到型腔需克服流道阻力，因此喷嘴压力 > 型腔压力
        {
            // 计算所有型腔近浇口传感器的逐点平均压力
            var nearGateCurves = cavityCurves.Where(c => c.SensorIndex <= 1).ToList();
            var injPressure = new float[n];
            float runnerFactor = 1.3f; // 流道压力放大系数（工业典型值 1.2~1.5）
            var rng = new Random(_config.MachineId.GetHashCode() + 1);

            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                foreach (var c in nearGateCurves)
                    if (i < c.PressureBar.Length) sum += c.PressureBar[i];
                double avg = nearGateCurves.Count > 0 ? sum / nearGateCurves.Count : 0;
                // 喷嘴压力 = 型腔平均 × 流道系数 + 随机噪声（±2%）
                injPressure[i] = (float)(avg * runnerFactor * (1.0 + (rng.NextDouble() - 0.5) * 0.04));
            }

            tasks.Add(StreamMachineParamAsync("InjPressure", "Bar", injPressure, timestamps, phases, cycleId, ct));
        }

        // ── 注射速度曲线：螺杆前进速率 ──
        // 注射阶段：恒定速度（≈设定值）；VP切换后：速度骤降；保压/冷却：≈0
        {
            var injSpeed = new float[n];
            float setpointSpeed = (float)actuals.InjectionSpeedMmS;
            var rng = new Random(_config.MachineId.GetHashCode() + 2);

            // 查找注射阶段和保压阶段的时间边界
            var injectPhase = phases.FirstOrDefault(p => p.Name == "Inject");
            var packPhase = phases.FirstOrDefault(p => p.Name == "Pack");
            float injectStartMs = injectPhase?.StartMs ?? 0;
            float injectEndMs = packPhase?.StartMs ?? (float)(cycleTimeS * 1000 * 0.2);

            for (int i = 0; i < n; i++)
            {
                float t = timestamps[i];
                if (t >= injectStartMs && t < injectEndMs)
                {
                    // 注射阶段：恒速 + 小噪声
                    injSpeed[i] = (float)(setpointSpeed * (1.0 + (rng.NextDouble() - 0.5) * 0.06));
                }
                else if (t >= injectEndMs && t < injectEndMs + 500)
                {
                    // VP切换过渡（500ms内速度线性降至保压速度的5%）
                    float progress = (t - injectEndMs) / 500f;
                    injSpeed[i] = (float)(setpointSpeed * (1.0 - progress) * 0.95 + setpointSpeed * 0.05);
                }
                else if (t >= injectEndMs + 500)
                {
                    // 保压/冷却阶段：极低速度（仅熔体补缩，约5%注射速度）渐降至0
                    float afterVp = t - (injectEndMs + 500);
                    float decay = Math.Max(0, 1.0f - afterVp / 3000f); // 3秒内从5%降至0
                    injSpeed[i] = (float)(setpointSpeed * 0.05 * decay);
                }
                else
                {
                    // 合模阶段等：速度为0
                    injSpeed[i] = 0;
                }
            }

            tasks.Add(StreamMachineParamAsync("InjSpeed", "mm/s", injSpeed, timestamps, phases, cycleId, ct));
        }

        return tasks;
    }

    /// <summary>
    /// 将单个机器级工艺参数以实时速率流式发布到 MQTT。
    /// 采用与型腔压力流完全相同的降采样和分块策略（1000Hz→100Hz，10点/块，100ms间隔），
    /// 确保示波器中所有参数通道具有一致的时间分辨率和刷新频率。
    ///
    /// MQTT 主题：molding/{MachineId}/machine/live
    /// </summary>
    /// <param name="paramName">参数名称（"InjPressure"、"InjSpeed"等）</param>
    /// <param name="unit">参数单位（"Bar"、"mm/s"等）</param>
    /// <param name="values">完整参数值数组（1000Hz 原始采样率）</param>
    /// <param name="timestamps">对应的时间戳数组（ms，与型腔压力共享同一基准）</param>
    /// <param name="phases">注塑阶段时间线定义</param>
    /// <param name="cycleId">当前模次ID</param>
    /// <param name="ct">取消令牌</param>
    private async Task StreamMachineParamAsync(string paramName, string unit,
        float[] values, float[] timestamps, List<CyclePhaseDefinition> phases,
        long cycleId, CancellationToken ct)
    {
        const int downsampleFactor = 10;  // 降采样系数：1000Hz → 100Hz
        const int chunkSize  = 10;        // 每块 10 个采样点
        const int intervalMs = 100;       // 发布间隔 100ms

        // 降采样
        var pts = new List<(float timeMs, double value)>();
        for (int i = 0; i < values.Length && i < timestamps.Length; i += downsampleFactor)
            pts.Add((timestamps[i], Math.Round(values[i], 1)));

        string topic = MqttTopics.MachineLive(_config.MachineId);
        int totalChunks = (int)Math.Ceiling(pts.Count / (double)chunkSize);

        for (int ci = 0; ci < totalChunks && !ct.IsCancellationRequested; ci++)
        {
            var chunkData = pts.Skip(ci * chunkSize).Take(chunkSize).ToList();
            var chunkValues = chunkData.Select(p => p.value).ToArray();
            var timeOffsets = chunkData.Select(p => p.timeMs).ToArray();
            float currentTimeMs = chunkData.Last().timeMs;
            string phase = phases.LastOrDefault(p => currentTimeMs >= p.StartMs)?.Name ?? "Idle";

            string json = JsonSerializer.Serialize(new
            {
                ParameterName  = paramName,
                Unit           = unit,
                CycleId        = cycleId,
                ChunkIndex     = ci,
                IsFirst        = ci == 0,
                IsLast         = ci == totalChunks - 1,
                Values         = chunkValues,
                TimeOffsets    = timeOffsets,
                Phase          = phase,
                Timestamp      = DateTimeOffset.UtcNow
            });

            await PublishAsync(topic, json, retain: false,
                MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce, ct);

            if (ci < totalChunks - 1)
                await Task.Delay(intervalMs, ct);
        }
    }

    /// <summary>
    /// 等待实时压力流传输完成，然后发布模次汇总消息。
    /// 设计意图：确保 HMI 在完整显示压力曲线后，边缘代理才收到质量判定结果。
    /// 这样 HMI 的曲线图和质量结果能在时序上保持一致，不会出现"结果先于曲线"的情况。
    /// </summary>
    /// <param name="message">待发布的模次汇总消息</param>
    /// <param name="ct">取消令牌</param>
    private async Task WaitThenPublishCycleAsync(object message, CancellationToken ct)
    {
        // 等待压力流任务（_streamingTask）完成
        await _streamingTask.ConfigureAwait(false);
        // 压力流结束后立即发布模次汇总
        await PublishCycleAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 发布机器状态消息（在线/离线）到 MQTT。
    /// 使用 retain=true，使 Broker 保存最新状态，新订阅者连接后能立即获取当前状态。
    /// 主题：molding/{MachineId}/status
    /// </summary>
    /// <param name="status">状态字符串，通常为 "Running" 或 "Offline"</param>
    private async Task PublishStatusAsync(string status)
    {
        string topic = MqttTopics.MachineStatus(_config.MachineId);
        string json = JsonSerializer.Serialize(new
        {
            MachineId = _config.MachineId,
            Status = status,                 // 机器状态（Running/Offline）
            Timestamp = DateTimeOffset.UtcNow,
            IsSimulated = true
        });
        // retain: true — Broker 保存此消息，新订阅者可立即获知机器状态
        await PublishAsync(topic, json, retain: true, qos: MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce, default);
    }

    /// <summary>
    /// 每 10 模次发布一次心跳消息，供边缘代理监控机器连接状态。
    /// 心跳包含本班次累计模次数和机器运行状态。
    /// 注意：不包含质量结果——质量判定由 EdgeAgent 负责，模拟器只发布原始数据。
    /// 主题：molding/{MachineId}/heartbeat
    /// </summary>
    /// <param name="ct">取消令牌</param>
    private async Task PublishHeartbeatAsync(CancellationToken ct)
    {
        string topic = MqttTopics.Heartbeat(_config.MachineId);
        string json = JsonSerializer.Serialize(new
        {
            MachineId = _config.MachineId,
            EdgeAgentId = "SIMULATOR",          // 标识数据来源为模拟器
            Status = "Running",
            ShotsThisShift = _shotCount,        // 本班次（或本次启动后）累计模次数
            Timestamp = DateTimeOffset.UtcNow,
            IsSimulated = true
        });
        await PublishAsync(topic, json, retain: false, qos: MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce, ct);
    }

    /// <summary>
    /// 底层 MQTT 发布方法。将 JSON 字符串发布到指定主题。
    /// 如果 MQTT 客户端未连接（网络中断、Broker 宕机等），静默跳过发布（不抛异常）。
    /// 调用方通过 qos 参数控制消息可靠性级别：
    ///   AtMostOnce (0)  = 最多一次，速度最快，允许丢包（适合实时压力流）
    ///   AtLeastOnce (1) = 至少一次，确认送达，适合重要记录（适合模次汇总）
    /// </summary>
    /// <param name="topic">MQTT 主题路径（如 "molding/IMM-001/cycle/completed"）</param>
    /// <param name="payload">消息内容（JSON 字符串）</param>
    /// <param name="retain">是否要求 Broker 保留最新消息</param>
    /// <param name="qos">消息服务质量级别</param>
    /// <param name="ct">取消令牌</param>
    private async Task PublishAsync(string topic, string payload, bool retain,
        MQTTnet.Protocol.MqttQualityOfServiceLevel qos, CancellationToken ct)
    {
        if (!_mqttClient.IsConnected) return; // 未连接时静默跳过（不抛异常，等下次重连）

        var msg = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(qos)
            .WithRetainFlag(retain)
            .Build();
        await _mqttClient.PublishAsync(msg, ct);
    }

    /// <summary>
    /// 更新工艺参数漂移状态。
    /// 模拟真实机器长期运行时的缓慢性能退化：
    ///   - 缓冲垫量每 100 模次漂移一次（螺杆磨损导致计量位置偏移）
    ///   - 温度以正弦函数缓慢振荡（模拟冷却水温的季节性变化）
    /// 如果配置禁用了漂移（EnableDrift=false），直接返回不做任何修改。
    /// </summary>
    private void UpdateDrift()
    {
        if (!_config.EnableDrift) return; // 漂移未启用则直接返回

        double driftRate = _config.DriftRatePctPerHundredShots;
        _drift.ShotCount = _shotCount;

        // 每 100 模次：缓冲垫量增加（模拟螺杆磨损导致的计量位置偏移）
        if (_shotCount % 100 == 0)
            _drift.CushionDriftMm += driftRate * 0.01; // 每百模增加约 0.001mm

        // 温度以正弦波缓慢振荡，周期约 500 模次（±2°C）
        // 这模拟了冷却水温随季节或班次变化的长周期波动
        _drift.TempDriftDegC = Math.Sin(_shotCount / 500.0) * 2.0;
    }

    /// <summary>
    /// 根据当前系统时间获取当前班次名称。
    /// 班次划分（按工厂常用三班制）：
    ///   00:00 ~ 07:59 = 夜班（Night）
    ///   08:00 ~ 15:59 = 白班（Day）
    ///   16:00 ~ 23:59 = 晚班（Evening）
    /// </summary>
    /// <returns>班次名称字符串（"Night"/"Day"/"Evening"）</returns>
    private static string GetCurrentShift()
    {
        int hour = DateTime.Now.Hour;
        return hour < 8 ? "Night" : hour < 16 ? "Day" : "Evening";
    }

    /// <summary>
    /// 根据机器配置创建基准工艺参数设定值（不含噪声的理想目标值）。
    /// 这些参数作为每模次生成实际参数的基准（起始点），由 MachineParameterGenerator 叠加随机噪声后使用。
    /// 冷却时间设为总周期时间的 45%（典型比例：28.5s × 0.45 ≈ 12.8s）。
    /// 料筒温度根据材料类型自动选择（PP/PA66/PC/POM/ABS 各有不同温度区间）。
    /// </summary>
    /// <param name="config">机器配置（提供标称压力、温度、缓冲垫量等）</param>
    /// <returns>基准工艺参数设定值对象</returns>
    private static MachineSetpoints CreateBaseSetpoints(MachineSimConfig config) => new()
    {
        InjectionPressureBar = config.NominalInjectionPressureBar, // 标称注射压力（Bar）
        PackingPressureBar   = config.NominalPackingPressureBar,   // 标称保压压力（Bar）
        InjectionSpeedMmS    = 85.0,                               // 注射速度（mm/s）
        PackingTimeS         = 3.5,                                // 保压时间（s）
        CoolingTimeS         = config.NominalCycleTimeS * 0.45,   // 冷却时间 = 45% 总周期时间（s）
        BackPressureBar      = 80.0,                               // 背压（Bar）
        ScrewSpeedRpm        = 120.0,                              // 螺杆转速（rpm）
        BarrelTempsDegC      = GetBarrelTemps(config.MaterialType),// 料筒温度（°C，按材料类型）
        NozzleTempDegC       = config.NominalNozzleTempDegC,      // 喷嘴温度（°C）
        MoldTempFixedDegC    = config.NominalMoldTempDegC,        // 定模温度（°C）
        MoldTempMovingDegC   = config.NominalMoldTempDegC,        // 动模温度（°C）
        CushionMm            = config.NominalCushionMm,           // 缓冲垫量（mm）
        ShotWeightG          = 45.0                               // 注射量（g）
    };

    /// <summary>
    /// 根据机器配置创建基准压力曲线参数（描述理想曲线形状，不含随机变化）。
    /// TotalTimeMs 设置为完整周期时间（如 28500ms），让压力数组覆盖完整注塑周期，
    /// 包含合模、注射、保压、冷却、开模、顶出、待机所有阶段。
    /// 各型腔设置轻微不平衡（每增加一腔降低 2%），模拟流道长度差异。
    /// </summary>
    /// <param name="config">机器配置（提供腔数、标称压力、周期时间等）</param>
    /// <returns>基准压力曲线参数对象</returns>
    private static CavityPressureProfile CreatePressureProfile(MachineSimConfig config)
    {
        // 设置型腔平衡系数：腔 1 最高（1.0），每增加一腔降低 2%
        // 例如 4 腔：[1.00, 0.98, 0.96, 0.94]
        var balanceFactors = new float[config.CavityCount];
        for (int i = 0; i < config.CavityCount; i++)
            balanceFactors[i] = 1.0f - i * 0.02f;

        return new CavityPressureProfile
        {
            PeakPressureBar      = (float)config.NominalInjectionPressureBar * 0.95f, // 峰值 = 注射压力的 95%（Bar）
            PackingPressureBar   = (float)config.NominalPackingPressureBar,            // 保压压力（Bar）
            FillTimeS            = 0.8f,                                               // 充填时间（s）
            PackingTimeS         = 3.5f,                                               // 保压时间（s）
            CoolingTauS          = 2.5f,                                               // 冷却衰减时间常数（s）
            // 总时长 = 完整周期时间（ms），确保压力数组覆盖合模→顶出→待机全过程
            TotalTimeMs          = (float)(config.NominalCycleTimeS * 1000),           // 总时长（ms）
            SamplingRateHz       = 1000f,                                              // 采样率（Hz）
            CavityBalanceFactors = balanceFactors                                      // 各腔平衡系数数组
        };
    }

    /// <summary>
    /// 根据材料类型返回料筒各段温度设定值数组。
    /// 不同塑料材料的加工温度窗口差异很大，使用错误的温度会导致降解或充填不良。
    /// 数组顺序：[料斗端, 段2, 段3, 段4, 喷嘴端]（从低温到高温逐渐升高）
    /// </summary>
    /// <param name="material">材料类型字符串（不区分大小写）</param>
    /// <returns>5 段料筒温度数组（摄氏度，°C）</returns>
    private static double[] GetBarrelTemps(string material) => material.ToUpper() switch
    {
        "PP"   => new double[] { 200, 210, 215, 220, 225 }, // 聚丙烯（PP），加工温度较低
        "PA66" => new double[] { 260, 270, 275, 280, 285 }, // 尼龙66（PA66），需要较高温度
        "PC"   => new double[] { 270, 280, 285, 290, 295 }, // 聚碳酸酯（PC），最高加工温度
        "POM"  => new double[] { 175, 180, 185, 190, 195 }, // 聚甲醛（POM），温度敏感（易分解）
        _ =>      new double[] { 220, 230, 235, 240, 245 }  // 默认 ABS，通用温度范围
    };
}
