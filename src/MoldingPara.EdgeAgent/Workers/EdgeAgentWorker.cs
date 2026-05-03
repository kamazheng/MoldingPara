using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MoldingPara.EdgeAgent.Configuration;
using MoldingPara.EdgeAgent.Pipeline;
using MoldingPara.Infrastructure.Mqtt;
using MoldingPara.Shared.Messages;
using MQTTnet.Protocol;

namespace MoldingPara.EdgeAgent.Workers;

/// <summary>
/// 边缘代理后台工作服务，是整个边缘代理应用程序的主循环。
/// 作为 .NET BackgroundService，在应用启动时自动运行，关闭时优雅停止。
///
/// 主要职责：
///   1. 启动时连接到 MQTT Broker
///   2. 订阅所有被管理注塑机的"周期完成"事件
///   3. 收到事件后调用 CycleProcessor 进行质量判定（< 50ms）
///   4. 将分拣命令立即发布回 MQTT（极低延迟路径）
///   5. 将加工后的周期数据转发到中心服务器（带质量决策信息）
///   6. 定期发布心跳消息（默认每 30 秒）
/// </summary>
public class EdgeAgentWorker : BackgroundService
{
    private readonly EdgeAgentConfig _config;                    // 边缘代理配置
    private readonly IMqttClientService _mqtt;                   // MQTT 客户端服务
    private readonly CycleProcessor _cycleProcessor;             // 周期处理管线（质量判定核心）
    private readonly ILogger<EdgeAgentWorker> _logger;           // 日志记录器
    private readonly Dictionary<string, int> _cycleCounters = new(); // 各机器的周期计数器（当班模次统计）

    /// <summary>
    /// 构造函数，通过依赖注入获取所有依赖服务。
    /// </summary>
    public EdgeAgentWorker(
        IOptions<EdgeAgentConfig> config,
        IMqttClientService mqtt,
        CycleProcessor cycleProcessor,
        ILogger<EdgeAgentWorker> logger)
    {
        _config = config.Value;
        _mqtt = mqtt;
        _cycleProcessor = cycleProcessor;
        _logger = logger;
    }

    /// <summary>
    /// 后台服务主方法，由 .NET 托管服务框架在应用启动时调用。
    /// 执行流程：连接 MQTT → 订阅各机器主题 → 订阅配置更新 → 进入心跳定时循环。
    /// </summary>
    /// <param name="stoppingToken">取消令牌，应用关闭时触发，用于优雅停止</param>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Edge Agent {AgentId} starting. Managing {Count} machine(s): {Machines}",
            _config.AgentId,
            _config.AssignedMachines.Count,
            string.Join(", ", _config.AssignedMachines));

        // ── 步骤1：连接到 MQTT Broker ──────────────────────────────────────────
        await _mqtt.ConnectAsync(stoppingToken);

        // ── 步骤2：为每台被管理的机器订阅"原始周期数据"事件 ─────────────────────
        // 新架构：订阅 cycle/raw（模拟器/DAQ 发布的原始数据，不含质量判定）
        foreach (var machineId in _config.AssignedMachines)
        {
            // 订阅新版 cycle/raw 主题（使用集中定义的主题常量，避免硬编码字符串不一致）
            await _mqtt.SubscribeAsync(MqttTopics.CycleRaw(machineId), (t, payload) => OnCycleRawAsync(machineId, payload), MqttQualityOfServiceLevel.AtLeastOnce);

            // 向后兼容：也订阅旧版 cycle/completed 主题（防止旧模拟器未升级）
            #pragma warning disable CS0618 // 有意使用已废弃的方法以保持向后兼容
            await _mqtt.SubscribeAsync(MqttTopics.CycleCompleted(machineId), (t, payload) => OnCycleRawAsync(machineId, payload), MqttQualityOfServiceLevel.AtLeastOnce);
            #pragma warning restore CS0618

            _logger.LogInformation("Subscribed to cycle events for machine {MachineId} (raw + legacy)", machineId);
        }

        // ── 步骤3：订阅来自中心服务器的配置更新指令 ───────────────────────────
        await _mqtt.SubscribeAsync(MqttTopics.EdgeConfigUpdate(_config.AgentId),
            (t, payload) => OnConfigUpdateAsync(payload));

        _logger.LogInformation("Edge Agent {AgentId} ready and listening.", _config.AgentId);

        // ── 步骤4：心跳定时器循环（直到应用关闭） ─────────────────────────────
        using var heartbeatTimer = new PeriodicTimer(TimeSpan.FromSeconds(_config.HeartbeatIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await heartbeatTimer.WaitForNextTickAsync(stoppingToken);
                await PublishAgentHeartbeatAsync(stoppingToken);
            }
            catch (OperationCanceledException) { break; } // 正常关闭，退出循环
        }

        _logger.LogInformation("Edge Agent {AgentId} shutting down.", _config.AgentId);
    }

    /// <summary>
    /// 处理某台机器的原始周期数据（MQTT 消息回调）。
    /// 新架构核心流程：
    ///   1. 接收模拟器/DAQ 发布的原始周期数据（不含质量判定）
    ///   2. 调用 CycleProcessor 进行质量判定（目标 &lt; 50ms）
    ///   3. 发布质量判定结果到 quality/decision 主题
    ///   4. 若启用自动分拣，立即发布分拣命令到 command/sort
    ///   5. 将加工后的周期数据（附带质量决策）转发到中心服务器
    /// </summary>
    /// <param name="machineId">产生事件的机器编号</param>
    /// <param name="payload">原始 MQTT 消息负载（RawCycleMessage 的 JSON）</param>
    private async Task OnCycleRawAsync(string machineId, string payload)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();

            // ── 质量判定（核心处理，目标 < 50ms）──────────────────────────────────
            var (decision, sortingCommand) = _cycleProcessor.ProcessCycleMessage(machineId, payload);

            sw.Stop();

            // ── 发布质量判定结果到 quality/decision 主题 ─────────────────────────
            // 这是新架构的关键：质量判定结果由 EdgeAgent 发布，而非模拟器
            await PublishQualityDecisionAsync(machineId, decision, sw.ElapsedMilliseconds);

            // ── 发布分拣命令（极低延迟路径，使用 QoS 0 不等待 ACK）──────────────
            if (_config.EnableAutoSorting)
            {
                string sortTopic = MqttTopics.SortingCommand(machineId);
                string sortJson = JsonSerializer.Serialize(new
                {
                    MachineId       = machineId,
                    CycleId         = sortingCommand.CycleId,
                    BinTarget       = (int)sortingCommand.BinTarget,
                    Decision        = decision.Result.ToString(),
                    EjectionDelayMs = (int)sortingCommand.EjectionDelay.TotalMilliseconds,
                    RequiresStop    = sortingCommand.RequiresImmediateStop,
                    IssuedAt        = sortingCommand.IssuedAt,
                    ProcessingMs    = sw.ElapsedMilliseconds
                });
                await _mqtt.PublishAsync(sortTopic, sortJson, MqttQualityOfServiceLevel.AtMostOnce);
            }

            // ── 转发加工后的周期数据到中心服务器 ────────────────────────────────
            await ForwardEnrichedCycleAsync(machineId, payload, decision);

            _logger.LogDebug("Machine {MachineId}: {Result} in {Ms}ms", machineId, decision.Result, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing cycle for machine {MachineId}", machineId);
        }
    }

    /// <summary>
    /// 将质量判定结果发布到 quality/decision 主题。
    /// 这是新架构的核心——质量判定由 EdgeAgent 发布，Desktop HMI 和 Server 都订阅此主题。
    /// 包含：质量结果（Good/Suspect/Scrap）、分拣仓位、违规列表、置信度、处理耗时。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="decision">质量决策对象</param>
    /// <param name="processingMs">处理耗时（毫秒）</param>
    private async Task PublishQualityDecisionAsync(string machineId,
        MoldingPara.Domain.Entities.Quality.QualityDecision decision, long processingMs)
    {
        try
        {
            string topic = MqttTopics.QualityDecision(machineId);
            string json = JsonSerializer.Serialize(new
            {
                MachineId       = machineId,
                CycleId         = decision.CycleId,
                Result          = decision.Result.ToString(),       // "Good"/"Suspect"/"Scrap"
                SortingBin      = decision.Result switch
                {
                    Domain.Enums.QualityResult.Good    => 1,
                    Domain.Enums.QualityResult.Suspect => 3,
                    _                                  => 2
                },
                Source          = "EdgeAgent",                      // 判定来源
                AgentId         = _config.AgentId,                  // 哪个边缘代理做的判定
                ConfidenceScore = decision.ConfidenceScore,         // 置信度（0~1）
                Violations      = decision.Violations.Select(v => new
                {
                    v.ParameterName,
                    Type = v.ViolationType.ToString(),
                    v.ActualValue,
                    v.LimitValue,
                    v.Description
                }),
                DecisionTime    = decision.DecisionTime,
                ProcessingMs    = processingMs                      // 处理耗时（用于延迟监控）
            });
            // 使用 QoS 1 确保质量判定至少送达一次
            await _mqtt.PublishAsync(topic, json, MqttQualityOfServiceLevel.AtLeastOnce);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish quality decision for machine {MachineId}", machineId);
        }
    }

    /// <summary>
    /// 将原始周期消息与边缘代理的质量决策合并，转发到中心服务器的 MQTT 主题。
    /// 转发的消息格式：{ OriginalPayload: "...", EdgeDecision: {...}, AgentId: "..." }
    /// 服务器端的 MqttIngestionService 会从 OriginalPayload 中解析周期数据，
    /// 并从 EdgeDecision 中获取质量判定结果。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="originalPayload">原始的 MQTT 消息 JSON 字符串</param>
    /// <param name="decision">边缘代理的质量决策结果</param>
    private async Task ForwardEnrichedCycleAsync(string machineId, string originalPayload,
        MoldingPara.Domain.Entities.Quality.QualityDecision decision)
    {
        try
        {
            // 构建"加工后"消息：将原始消息和质量决策封装在一起
            var enriched = new
            {
                OriginalPayload = originalPayload, // 原始消息原样保留（服务器负责解析）
                EdgeDecision = new
                {
                    Result         = decision.Result.ToString(),     // 质量结果字符串
                    Source         = decision.Source.ToString(),     // 决策来源
                    // 所有违规项的摘要（不包含完整对象，减少消息体积）
                    Violations     = decision.Violations.Select(v => new
                    {
                        v.ParameterName,
                        Type         = v.ViolationType.ToString(),
                        v.ActualValue,
                        v.LimitValue,
                        v.Description
                    }),
                    ConfidenceScore = decision.ConfidenceScore,     // 决策置信度
                    DecisionTime    = decision.DecisionTime          // 决策时间
                },
                AgentId = _config.AgentId                           // 标识来自哪个边缘代理
            };

            // 发布到 "enriched"（加工后）主题，与原始 "completed" 主题区分
            string forwardTopic = MqttTopics.CycleEnriched(machineId);
            await _mqtt.PublishAsync(forwardTopic, JsonSerializer.Serialize(enriched), MqttQualityOfServiceLevel.AtLeastOnce);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to forward enriched cycle for machine {MachineId}", machineId);
        }
    }

    /// <summary>
    /// 处理来自中心服务器的配置更新消息。
    /// 将 JSON 负载反序列化为 ProcessMonitoringConfig 并应用到 CycleProcessor，
    /// 使下一个周期开始使用新的参数限值。
    /// </summary>
    /// <param name="payload">配置更新消息的 JSON 内容，应包含 MachineId 字段标识目标机器</param>
    private async Task OnConfigUpdateAsync(string payload)
    {
        try
        {
            var config = JsonSerializer.Deserialize<MoldingPara.Domain.Entities.ProcessMonitoringConfig>(
                payload, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (config != null && !string.IsNullOrEmpty(config.MachineId))
            {
                _cycleProcessor.UpdateMonitoringConfig(config.MachineId, config);
                _logger.LogInformation("配置已更新：机器 {MachineId}，配置名 {ConfigName}",
                    config.MachineId, config.ConfigName);
            }
            else
            {
                _logger.LogWarning("收到无效的配置更新消息：缺少 MachineId 字段");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "反序列化配置更新消息失败");
        }

        await Task.CompletedTask;
    }

    /// <summary>
    /// 定时发布边缘代理心跳消息到 MQTT，报告自身在线状态。
    /// 心跳内容包括：代理 ID、管理的机器列表、运行状态和当前时间戳。
    /// 服务器据此维护边缘代理在线状态，超时未收到则标记为离线。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    private async Task PublishAgentHeartbeatAsync(CancellationToken ct)
    {
        string heartbeatTopic = MqttTopics.EdgeHeartbeat(_config.AgentId);
        string json = JsonSerializer.Serialize(new
        {
            AgentId          = _config.AgentId,
            AssignedMachines = _config.AssignedMachines, // 此代理管理的机器列表
            Status           = "Running",                // 代理运行状态
            Timestamp        = DateTimeOffset.UtcNow,
            MachineCount     = _config.AssignedMachines.Count
        });
        // 心跳使用 QoS 0（最多一次），心跳丢失无关紧要，下次再发即可
        await _mqtt.PublishAsync(heartbeatTopic, json, MqttQualityOfServiceLevel.AtMostOnce, ct: ct);
    }
}
