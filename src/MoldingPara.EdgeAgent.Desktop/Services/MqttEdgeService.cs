using System.Text;
using System.Text.Json;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.Shared.Messages;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

namespace MoldingPara.EdgeAgent.Desktop.Services;

/// <summary>
/// 桌面HMI的MQTT客户端服务，负责连接MQTT Broker、订阅注塑机数据主题并将消息解析后通过事件推送给上层ViewModel。
/// 订阅以下三个主题：
///   molding/+/cavity/pressure/live  — 各模腔实时压力曲线数据块（+ 通配符匹配任意机台ID）
///   molding/+/cycle/completed       — 每个注射周期完成后的汇总数据和质量结果
///   molding/+/heartbeat             — 机台心跳包，用于监控连接状态
/// 使用 IDisposable 模式管理底层 MQTT 客户端资源，在应用退出时需调用 Dispose()。
/// </summary>
public class MqttEdgeService : IDisposable
{
    /// <summary>底层 MQTTnet 客户端实例，重连时会重新创建。</summary>
    private IMqttClient? _client;

    /// <summary>MQTTnet 工厂，用于创建客户端实例。</summary>
    private readonly MqttFactory _factory = new();

    /// <summary>MQTT Broker 主机地址，默认为本机 localhost，可通过 Configure() 修改。</summary>
    private string _brokerHost = "localhost";

    /// <summary>MQTT Broker 端口号，默认标准端口 1883，可通过 Configure() 修改。</summary>
    private int _brokerPort = 1883;

    /// <summary>标记对象是否已释放，防止重复释放资源。</summary>
    private bool _disposed;

    /// <summary>
    /// 嵌入式质量评估引擎（合并自 EdgeAgent 的 LocalQualityEvaluator）。
    /// 在本地直接完成质量判定，不再依赖外部 EdgeAgent 进程。
    /// </summary>
    private QualityEngine? _qualityEngine;

    /// <summary>
    /// 收到实时压力数据块时触发。参数：(机台ID, 压力数据包)。
    /// 示波器ViewModel订阅此事件来实时更新压力曲线图。
    /// </summary>
    public event Action<string, PressureLivePayload>? PressureReceived;

    /// <summary>
    /// 收到机器级工艺参数实时数据块时触发。参数：(机台ID, 参数数据包)。
    /// 示波器ViewModel订阅此事件，在型腔压力通道下方显示注射压力、注射速度等机器参数。
    /// </summary>
    public event Action<string, MachineLivePayload>? MachineParamReceived;

    /// <summary>
    /// 收到原始周期数据时触发。参数：(机台ID, 周期记录)。
    /// 包含机器工艺参数和型腔压力特征（不含质量判定）。
    /// SPC趋势图等需要原始数据的ViewModel订阅此事件。
    /// </summary>
    public event Action<string, CycleRecord>? CycleRawReceived;

    /// <summary>
    /// 收到质量判定结果时触发。参数：(机台ID, 质量结果字符串, 分拣仓位)。
    /// 质量结果由 EdgeAgent 发布（而非模拟器），包含：Good/Suspect/Scrap。
    /// 质量看板、报警日志等ViewModel订阅此事件。
    /// </summary>
    public event Action<string, string, int>? QualityDecisionReceived;

    /// <summary>
    /// 【已废弃】旧版周期完成事件，包含质量判定信息。
    /// 新架构中质量判定来自 EdgeAgent 的 quality/decision 主题。
    /// 保留此事件仅为向后兼容。
    /// </summary>
    [Obsolete("使用 CycleRawReceived + QualityDecisionReceived 替代")]
    public event Action<string, CycleRecord>? CycleCompleted;

    /// <summary>
    /// 收到心跳消息时触发。参数：(机台ID, 心跳消息)。
    /// 可用于监控各机台的在线状态和通信延迟。
    /// </summary>
    public event Action<string, HeartbeatMessage>? HeartbeatReceived;

    /// <summary>
    /// MQTT 连接状态变化时触发。参数：true=已连接，false=已断开。
    /// 主窗口ViewModel订阅此事件来更新连接状态指示灯颜色和文字。
    /// </summary>
    public event Action<bool>? ConnectionChanged;

    /// <summary>当前是否已连接到 MQTT Broker。底层客户端为 null 时返回 false。</summary>
    public bool IsConnected => _client?.IsConnected ?? false;

    /// <summary>
    /// 更新 MQTT Broker 连接参数。调用后需重新调用 ConnectAsync() 才会生效。
    /// </summary>
    /// <param name="host">Broker 主机地址，例如 "192.168.1.100" 或 "localhost"。</param>
    /// <param name="port">Broker 端口号，标准MQTT端口为 1883，TLS端口为 8883。</param>
    public void Configure(string host, int port)
    {
        _brokerHost = host;
        _brokerPort = port;
    }

    /// <summary>
    /// 注入嵌入式质量评估引擎。注入后收到 /cycle/raw 时将在本地完成质量判定，
    /// 并发布 /quality/decision 到 MQTT（供 Server 消费）。
    /// </summary>
    public void SetQualityEngine(QualityEngine engine) => _qualityEngine = engine;

    /// <summary>
    /// 异步连接到 MQTT Broker，并订阅所有需要监听的主题。
    /// 如果之前已有连接，会先销毁旧客户端再重新创建（实现重连效果）。
    /// 连接失败时不抛出异常，而是通过 ConnectionChanged(false) 事件通知上层。
    /// </summary>
    /// <param name="ct">取消令牌，用于在应用关闭时中止连接操作。</param>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        // 销毁旧客户端，释放底层 TCP 连接资源
        _client?.Dispose();
        _client = _factory.CreateMqttClient();

        // 连接成功回调：通知上层并立即订阅所有数据主题
        _client.ConnectedAsync += async e =>
        {
            ConnectionChanged?.Invoke(true);
            // 使用 + 通配符订阅所有机台的数据，无需为每台机器单独订阅
            // 使用集中定义的主题通配符常量，保证所有项目的主题路径一致
            #pragma warning disable CS0618 // 有意订阅已废弃的 cycle/completed 主题以保持向后兼容
            await _client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                .WithTopicFilter(MqttTopics.AllCavityPressureLive)   // 实时压力曲线（型腔级）
                .WithTopicFilter(MqttTopics.AllMachineLive)          // 实时机器参数（注射压力/速度等）
                .WithTopicFilter(MqttTopics.AllCyclesRaw)            // 原始周期数据（新架构）
                .WithTopicFilter(MqttTopics.AllCyclesCompleted)      // 向后兼容旧版
                .WithTopicFilter(MqttTopics.AllQualityDecisions)     // EdgeAgent 质量判定结果
                .WithTopicFilter(MqttTopics.AllHeartbeats)           // 心跳
                .Build(), ct);
            #pragma warning restore CS0618
        };

        // 断开连接回调：通知上层连接已丢失
        _client.DisconnectedAsync += e =>
        {
            ConnectionChanged?.Invoke(false);
            return Task.CompletedTask;
        };

        // 注册消息接收处理函数
        _client.ApplicationMessageReceivedAsync += OnMessageReceived;

        // 构建连接选项：TCP地址、唯一客户端ID、清除会话、30秒心跳保活
        var opts = new MqttClientOptionsBuilder()
            .WithTcpServer(_brokerHost, _brokerPort)
            .WithClientId($"EdgeAgentHMI-{Guid.NewGuid():N}") // 使用随机ID避免多实例冲突
            .WithCleanSession()                                 // 不保留离线消息队列
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))     // 30秒发一次PING保活
            .Build();

        try
        {
            await _client.ConnectAsync(opts, ct);
        }
        catch
        {
            // 连接失败（Broker不可达、网络问题等）时静默处理，通知上层连接失败
            ConnectionChanged?.Invoke(false);
        }
    }

    /// <summary>
    /// 异步断开与 MQTT Broker 的连接。仅在当前已连接时发送断开握手包，否则直接返回。
    /// </summary>
    public async Task DisconnectAsync()
    {
        if (_client is { IsConnected: true })
            await _client.DisconnectAsync();
    }

    /// <summary>
    /// MQTT 消息接收处理函数，根据主题路径将消息分发给对应的事件处理逻辑。
    /// 所有 JSON 解析错误都被静默忽略，不会因单条消息格式错误导致整个服务崩溃。
    /// </summary>
    /// <param name="e">MQTT消息接收事件参数，包含主题和消息体。</param>
    private Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs e)
    {
        var topic = e.ApplicationMessage.Topic;
        // 将 MQTT 消息体字节数组解码为 UTF-8 字符串（JSON格式）
        var payload = Encoding.UTF8.GetString(e.ApplicationMessage.PayloadSegment);

        try
        {
            var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

            if (topic.EndsWith("/cavity/pressure/live"))
            {
                // 实时压力曲线数据块：解析后触发 PressureReceived 事件供示波器使用
                var machineId = ExtractMachineId(topic, 3);
                var data = JsonSerializer.Deserialize<PressureLivePayload>(payload, jsonOpts);
                if (data != null)
                    PressureReceived?.Invoke(machineId, data);
            }
            else if (topic.EndsWith("/machine/live"))
            {
                // 机器级工艺参数实时数据块：注射压力、注射速度等时间序列
                var machineId = ExtractMachineId(topic, 3);
                var data = JsonSerializer.Deserialize<MachineLivePayload>(payload, jsonOpts);
                if (data != null)
                    MachineParamReceived?.Invoke(machineId, data);
            }
            else if (topic.EndsWith("/cycle/raw"))
            {
                // 原始周期数据由模拟器/DAQ 发布，在本地直接完成质量判定（合并自 EdgeAgent）
                var machineId = ExtractMachineId(topic, 3);
                var msg = JsonSerializer.Deserialize<RawCycleMessage>(payload, jsonOpts);
                if (msg != null)
                {
                    var record = MapRawToRecord(msg, machineId);

                    // ── 嵌入式质量评估（来自 EdgeAgent 的核心逻辑）──────────────
                    if (_qualityEngine != null)
                    {
                        var eval = _qualityEngine.Evaluate(record);
                        record.QualityResult = eval.Result;
                        record.SortingBin = eval.SortingBin;
                        // 异步发布质量判定到 MQTT，供 Server 消费
                        _ = PublishQualityDecisionAsync(machineId, record, eval);
                    }

                    CycleRawReceived?.Invoke(machineId, record);
#pragma warning disable CS0618
                    CycleCompleted?.Invoke(machineId, record);
#pragma warning restore CS0618
                }
            }
            else if (topic.EndsWith("/cycle/completed"))
            {
                // 向后兼容：旧版周期完成消息（含质量判定）
#pragma warning disable CS0618 // 已标记为 Obsolete，此处保留向后兼容
                var machineId = ExtractMachineId(topic, 3);
                var msg = JsonSerializer.Deserialize<CycleCompletedMessage>(payload, jsonOpts);
                if (msg != null)
                {
                    var record = MapToRecord(msg, machineId);
                    CycleCompleted?.Invoke(machineId, record);
                    // 同时触发新事件，让新代码也能收到数据
                    CycleRawReceived?.Invoke(machineId, record);
                }
#pragma warning restore CS0618
            }
            else if (topic.EndsWith("/quality/decision"))
            {
                // 质量判定结果（自身发布 或 外部 EdgeAgent 发布，后者作为备用路径）
                var machineId = ExtractMachineId(topic, 3);
                var msg = JsonSerializer.Deserialize<JsonElement>(payload, jsonOpts);
                string result = msg.TryGetProperty("Result", out var r) ? r.GetString() ?? "Good" : "Good";
                int sortingBin = msg.TryGetProperty("SortingBin", out var sb) ? sb.GetInt32() :
                    result == "Scrap" ? 2 : result == "Suspect" ? 3 : 1;
                QualityDecisionReceived?.Invoke(machineId, result, sortingBin);
            }
            else if (topic.EndsWith("/heartbeat"))
            {
                // 心跳消息：解析后触发 HeartbeatReceived 事件供连接状态监控使用
                var machineId = ExtractMachineId(topic, 2);
                var hb = JsonSerializer.Deserialize<HeartbeatMessage>(payload, jsonOpts);
                if (hb != null)
                    HeartbeatReceived?.Invoke(machineId, hb);
            }
        }
        catch
        {
            // 静默忽略任何解析错误，防止单条坏消息影响整体服务
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 从 MQTT 主题路径中提取机台ID。
    /// 主题格式为 molding/{machineId}/...，机台ID固定在第2段（索引1）。
    /// </summary>
    /// <param name="topic">完整的 MQTT 主题字符串，例如 "molding/IMM-001/cycle/completed"。</param>
    /// <param name="segmentsFromEnd">保留参数（当前未使用），预留给未来支持不同主题层级深度。</param>
    /// <returns>提取到的机台ID字符串；主题格式不符时返回 "UNKNOWN"。</returns>
    private static string ExtractMachineId(string topic, int segmentsFromEnd)
    {
        var parts = topic.Split('/');
        // 主题格式：molding / {machineId} / ...，机台ID在索引1的位置
        return parts.Length >= 2 ? parts[1] : "UNKNOWN";
    }

    /// <summary>
    /// 将新版 RawCycleMessage（不含质量判定）映射为桌面层使用的 CycleRecord 模型。
    /// 质量结果留空（"Pending"），等待 EdgeAgent 发布 quality/decision 后再更新。
    /// </summary>
    /// <param name="msg">从 MQTT 消息反序列化得到的原始周期数据。</param>
    /// <param name="machineId">从主题中提取的机台ID。</param>
    /// <returns>填充好工艺参数字段的 CycleRecord 实例（质量字段为待定）。</returns>
    private static CycleRecord MapRawToRecord(RawCycleMessage msg, string machineId)
    {
        return new CycleRecord
        {
            MachineId = string.IsNullOrEmpty(msg.MachineId) ? machineId : msg.MachineId,
            CycleNumber = msg.CycleNumber,
            Timestamp = msg.PublishedAt == default ? DateTimeOffset.Now : msg.PublishedAt,
            QualityResult = "Pending",  // 原始数据不含质量判定，等待 EdgeAgent 的 quality/decision
            SortingBin = 0,             // 0 表示尚未分拣
            InjectionPressureBar = msg.InjectionPressureBar,
            CushionMm = msg.CushionMm,
            PackingPressureBar = msg.PackingPressureBar,
            CycleTimeSeconds = msg.CycleTimeSeconds,
            NozzleTempDegC = msg.NozzleTempDegC,
            CavityFeatures = msg.CavityFeatures.Select(f => new CavityFeatureRecord
            {
                CavityNumber = f.CavityNumber,
                SensorPosition = f.SensorPosition,
                SensorIndex = f.SensorIndex,
                PeakPressureBar = f.PeakPressureBar,
                TimeToPeakMs = f.TimeToPeakMs,
                FillTimeMs = f.FillTimeMs,
                AreaUnderCurveBarMs = f.AreaUnderCurveBarMs,
                GateFreezingTimeMs = f.GateFreezingTimeMs,
                FillPhaseAucBarMs = f.FillPhaseAucBarMs,
                PackingPhaseAucBarMs = f.PackingPhaseAucBarMs
            }).ToList()
        };
    }

    /// <summary>
    /// 【已废弃】将旧版 CycleCompletedMessage 映射为 CycleRecord（向后兼容）。
    /// 新架构中使用 MapRawToRecord + quality/decision 事件替代。
    /// </summary>
    /// <param name="msg">从 MQTT 消息反序列化得到的共享消息对象。</param>
    /// <param name="machineId">从主题中提取的机台ID，当消息体中 MachineId 为空时用作后备值。</param>
    /// <returns>填充好所有字段的 CycleRecord 实例。</returns>
    private static CycleRecord MapToRecord(CycleCompletedMessage msg, string machineId)
    {
        return new CycleRecord
        {
            // 消息体中的MachineId优先，为空时使用从主题提取的值
            MachineId = string.IsNullOrEmpty(msg.MachineId) ? machineId : msg.MachineId,
            CycleNumber = msg.CycleNumber,
            // 消息体时间戳无效时取当前时间，防止显示 1970-01-01
            Timestamp = msg.PublishedAt == default ? DateTimeOffset.Now : msg.PublishedAt,
            QualityResult = msg.QualityResult,
            SortingBin = msg.SortingBin,
            InjectionPressureBar = msg.InjectionPressureBar,   // 注射压力（Bar）
            CushionMm = msg.CushionMm,                         // 缓冲量（mm）
            PackingPressureBar = msg.PackingPressureBar,        // 保压压力（Bar）
            CycleTimeSeconds = msg.CycleTimeSeconds,           // 循环时间（s）
            NozzleTempDegC = msg.NozzleTempDegC,               // 喷嘴温度（°C）
            // 逐一映射各模腔特征数据
            CavityFeatures = msg.CavityFeatures.Select(f => new CavityFeatureRecord
            {
                CavityNumber = f.CavityNumber,
                PeakPressureBar = f.PeakPressureBar,           // 峰值压力（Bar）
                TimeToPeakMs = f.TimeToPeakMs,                 // 达峰时间（ms）
                FillTimeMs = f.FillTimeMs,                     // 充填时间（ms）
                AreaUnderCurveBarMs = f.AreaUnderCurveBarMs,   // 曲线总面积（Bar·ms）
                GateFreezingTimeMs = f.GateFreezingTimeMs,     // 浇口冻结时间（ms）
                FillPhaseAucBarMs = f.FillPhaseAucBarMs,       // 充填段面积（Bar·ms）
                PackingPhaseAucBarMs = f.PackingPhaseAucBarMs  // 保压段面积（Bar·ms）
            }).ToList()
        };
    }

    /// <summary>
    /// 将质量判定结果发布到 MQTT 的 quality/decision 主题（合并自 EdgeAgent 的 EdgeAgentWorker）。
    /// Server 和其他订阅者可消费此消息。使用 QoS 1 确保至少送达一次。
    /// </summary>
    /// <param name="machineId">机台编号</param>
    /// <param name="record">已完成质量判定的周期记录</param>
    /// <param name="eval">质量评估结果（含违规详情和置信度）</param>
    private async Task PublishQualityDecisionAsync(string machineId, CycleRecord record, QualityEvaluation eval)
    {
        if (_client is not { IsConnected: true }) return;

        try
        {
            string topic = MqttTopics.QualityDecision(machineId);
            string json = JsonSerializer.Serialize(new
            {
                MachineId    = machineId,
                CycleNumber  = record.CycleNumber,
                Result       = eval.Result,
                SortingBin   = eval.SortingBin,
                Source       = "EmbeddedEdge",  // 标明由嵌入式引擎判定
                Confidence   = eval.Confidence,
                ProcessingMs = eval.LatencyMs,
                Violations   = eval.Violations.Select(v => new
                {
                    v.ParameterName,
                    v.ViolationType,
                    v.ActualValue,
                    v.LimitValue,
                    v.Description
                }),
                DecisionTime = DateTimeOffset.UtcNow
            });

            var message = new MqttApplicationMessageBuilder()
                .WithTopic(topic)
                .WithPayload(json)
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build();
            await _client.PublishAsync(message);
        }
        catch
        {
            // 发布失败不影响本地质量判定流程
        }
    }

    /// <summary>
    /// 释放托管资源（底层 MQTT 客户端）。
    /// 在应用关闭或重新连接时调用，使用 _disposed 标志防止重复释放。
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _client?.Dispose();
    }
}
