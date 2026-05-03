using System.Text.Json;
using MoldingPara.Server.Hubs;
using MoldingPara.Shared.DTOs;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Microsoft.AspNetCore.SignalR;
using MoldingPara.Infrastructure.SignalR;

namespace MoldingPara.Server.Services;

/// <summary>
/// MQTT 数据接入后台服务，是中心服务器接收边缘代理数据的入口。
/// 作为 BackgroundService，在 Server 启动时自动运行。
///
/// 支持两种运行模式（通过配置 Mqtt:UseEmbeddedBroker 切换）：
///   1. 内嵌 Broker 模式（开发/演示用）：
///      服务器自身启动一个 MQTT Broker，边缘代理直接连接到本服务器。
///      无需额外部署 MQTT 服务，适合本地测试。
///   2. 外部 Broker 订阅模式（生产用）：
///      服务器作为 MQTT 客户端，连接到已有的 MQTT Broker（如 EMQX、Mosquitto），
///      订阅 "molding/#" 获取所有机器数据。
///
/// 数据流向：
///   MQTT 消息 → RouteMessageAsync（按主题路由） → 各 Handler → SignalR 推送到前端
///                                                              → MachineRegistry 更新状态
///                                                              → CycleStore 存储周期数据
/// </summary>
public class MqttIngestionService : BackgroundService
{
    private readonly IHubContext<MachineHub, IMachineHubClient> _hub; // SignalR Hub，用于向前端推送实时数据
    private readonly MachineRegistry _registry;                       // 机器状态注册表
    private readonly CycleStore _cycleStore;                          // 周期数据缓冲区
    private readonly ILogger<MqttIngestionService> _logger;
    private readonly IConfiguration _configuration;
    // 外部 Broker 模式使用的 MQTT 客户端（内嵌模式时为 null）
    private MQTTnet.Client.MqttClient? _client;
    // 内嵌 Broker 模式使用的 MQTT 服务器实例（外部订阅模式时为 null）
    private MQTTnet.Server.MqttServer? _server;

    /// <summary>
    /// 构造函数，注入所有依赖服务。
    /// </summary>
    public MqttIngestionService(
        IHubContext<MachineHub, IMachineHubClient> hub,
        MachineRegistry registry,
        CycleStore cycleStore,
        ILogger<MqttIngestionService> logger,
        IConfiguration configuration)
    {
        _hub = hub;
        _registry = registry;
        _cycleStore = cycleStore;
        _logger = logger;
        _configuration = configuration;
    }

    /// <summary>
    /// 后台服务主方法：根据配置选择启动内嵌 Broker 或连接到外部 Broker，
    /// 然后等待消息到来（阻塞直到应用关闭）。
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 读取配置决定运行模式，默认为内嵌 Broker（开发模式）
        bool useEmbeddedBroker = _configuration.GetValue("Mqtt:UseEmbeddedBroker", true);

        if (useEmbeddedBroker)
            await StartEmbeddedBrokerAsync(stoppingToken);   // 启动内嵌 MQTT Broker
        else
            await ConnectAsSubscriberAsync(stoppingToken);    // 作为客户端连接外部 Broker

        _logger.LogInformation("MQTT Ingestion Service ready. Waiting for messages...");
        // 无限等待，直到收到取消信号（应用关闭）
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// 启动内嵌 MQTT Broker（适用于开发和演示环境）。
    /// Broker 在配置的端口（默认 1883）监听，并挂载消息拦截器处理所有发布消息。
    /// </summary>
    private async Task StartEmbeddedBrokerAsync(CancellationToken ct)
    {
        var factory = new MqttFactory();
        _server = factory.CreateMqttServer(new MqttServerOptionsBuilder()
            .WithDefaultEndpoint()
            .WithDefaultEndpointPort(_configuration.GetValue("Mqtt:BrokerPort", 1883))
            .Build());

        // 注册消息拦截器：每条发布到此 Broker 的消息都会经过此回调
        _server.InterceptingPublishAsync += OnMessagePublishedToServerAsync;

        await _server.StartAsync();
        _logger.LogInformation("Embedded MQTT broker started on port {Port}",
            _configuration.GetValue("Mqtt:BrokerPort", 1883));
    }

    /// <summary>
    /// 作为 MQTT 客户端连接到外部 Broker，并订阅 "molding/#" 主题（所有注塑机数据）。
    /// 适用于生产环境（使用 EMQX / Mosquitto 等专业 MQTT Broker）。
    /// </summary>
    private async Task ConnectAsSubscriberAsync(CancellationToken ct)
    {
        var factory = new MqttFactory();
        _client = (MQTTnet.Client.MqttClient)factory.CreateMqttClient();

        // 注册消息接收回调
        _client.ApplicationMessageReceivedAsync += async e =>
        {
            string topic = e.ApplicationMessage.Topic;
            string payload = e.ApplicationMessage.ConvertPayloadToString() ?? string.Empty;
            await RouteMessageAsync(topic, payload);
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(
                _configuration["Mqtt:BrokerHost"] ?? "localhost",
                _configuration.GetValue("Mqtt:BrokerPort", 1883))
            // 客户端 ID 加随机后缀，防止多实例启动时 ID 冲突
            .WithClientId("central-server-" + Guid.NewGuid().ToString("N")[..8])
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
            .Build();

        await _client.ConnectAsync(options, ct);
        // 订阅 "molding/#" 获取所有注塑机的所有数据（使用 QoS 1 确保不丢消息）
        await _client.SubscribeAsync(new MqttTopicFilterBuilder().WithTopic("molding/#").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        _logger.LogInformation("Connected to external MQTT broker as subscriber");
    }

    /// <summary>
    /// 内嵌 Broker 模式的消息拦截回调：每条发布到 Broker 的消息都经过此处理。
    /// 调用 RouteMessageAsync 按主题路由消息。
    /// </summary>
    private async Task OnMessagePublishedToServerAsync(InterceptingPublishEventArgs e)
    {
        string topic = e.ApplicationMessage.Topic;
        string payload = e.ApplicationMessage.ConvertPayloadToString() ?? string.Empty;
        await RouteMessageAsync(topic, payload);
    }

    /// <summary>
    /// 消息路由器：根据 MQTT 主题判断消息类型，分发到对应的处理器。
    /// 支持的消息类型：周期完成、心跳、机器状态、质量决策、SPC报警、实时压力。
    /// 若主题不匹配任何已知类型，则忽略该消息。
    /// </summary>
    private async Task RouteMessageAsync(string topic, string payload)
    {
        try
        {
            // 按主题关键词路由到对应的处理方法
            if (topic.Contains("/cycle/raw") || topic.Contains("/cycle/completed") || topic.Contains("/cycle/enriched"))
                await HandleCycleMessageAsync(topic, payload);         // 原始周期数据 / 旧版周期完成 / 边缘代理加工后版本
            else if (topic.Contains("/heartbeat"))
                await HandleHeartbeatAsync(topic, payload);            // 心跳（更新在线状态）
            else if (topic.Contains("/status"))
                await HandleStatusMessageAsync(topic, payload);        // 机器状态变更
            else if (topic.Contains("/quality/decision"))
                await HandleQualityDecisionAsync(topic, payload);      // 质量决策结果
            else if (topic.Contains("/spc/alarm"))
                await HandleSpcAlarmAsync(topic, payload);             // SPC 报警
            else if (topic.Contains("/cavity/pressure/live"))
                await HandleLivePressureAsync(topic, payload);         // 型腔压力实时波形
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error routing MQTT message for topic {Topic}", topic);
        }
    }

    /// <summary>
    /// 处理注射周期数据消息（支持三种来源）：
    ///   1. cycle/raw — 新架构原始数据（不含质量判定），质量结果标为 "Pending"
    ///   2. cycle/enriched — 边缘代理加工后消息（含质量判定）
    ///   3. cycle/completed — 旧版兼容消息（含质量判定）
    /// 流程：映射为 CycleDto → 更新注册表 → 存储 → SignalR 推送 → 更新总览
    /// </summary>
    private async Task HandleCycleMessageAsync(string topic, string payload)
    {
        try
        {
            string machineId = ExtractMachineId(topic);
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);

            // 检查是否为边缘代理加工后的"enriched"消息（含原始消息 + 质量决策）
            JsonElement cycleData = msg;
            JsonElement? edgeDecision = null;
            if (msg.TryGetProperty("OriginalPayload", out var originalPayload))
            {
                // Enriched 消息：从 OriginalPayload 字段中提取原始周期数据
                cycleData = JsonSerializer.Deserialize<JsonElement>(originalPayload.GetString() ?? "{}");
                if (msg.TryGetProperty("EdgeDecision", out var ed)) edgeDecision = ed;
            }

            // 将 JSON 数据映射为 CycleDto 对象
            var cycleDto = MapToCycleDto(machineId, cycleData, edgeDecision);

            // 更新机器注册表：增加模次计数，更新合格率
            _registry.IncrementShot(machineId, cycleDto.QualityResult, cycleDto.CycleTimeSeconds);

            // 存入环形缓冲区（用于仪表盘历史数据查询）
            _cycleStore.AddCycle(cycleDto);

            // 通过 SignalR 推送给订阅此机器的所有前端客户端
            await _hub.Clients.Group($"machine:{machineId}").OnCycleCompleted(cycleDto);

            // 更新工厂总览并推送给所有订阅总览视图的客户端
            var overview = _registry.GetPlantOverview();
            await _hub.Clients.Group("plant:overview").OnPlantOverviewUpdated(overview);

            _logger.LogDebug("Cycle processed for {MachineId}: {Quality}", machineId, cycleDto.QualityResult);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling cycle message from {Topic}", topic);
        }
    }

    /// <summary>
    /// 处理机器心跳消息，更新机器的在线状态和当班统计数据。
    /// 将更新后的状态推送给前端（用于状态指示灯实时更新）。
    /// </summary>
    private async Task HandleHeartbeatAsync(string topic, string payload)
    {
        try
        {
            string machineId = ExtractMachineId(topic);
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);

            // 从心跳消息中提取状态信息，构建状态 DTO
            var status = new MachineStatusDto
            {
                MachineId      = machineId,
                Status         = msg.TryGetProperty("Status", out var s) ? s.GetString() ?? "Unknown" : "Unknown",
                LastHeartbeat  = DateTimeOffset.UtcNow,  // 记录最后心跳时间
                IsSimulated    = msg.TryGetProperty("IsSimulated", out var sim) && sim.GetBoolean(),
                TotalShotsToday= msg.TryGetProperty("ShotsThisShift", out var shots) ? shots.GetInt32() : 0,
                GoodRatePct    = msg.TryGetProperty("GoodRatePct", out var gr) ? gr.GetDouble() : 100
            };

            _registry.UpdateMachine(status);
            // 推送状态变化给前端，刷新对应机器的状态显示
            await _hub.Clients.Group($"machine:{machineId}").OnMachineStatusChanged(status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling heartbeat from {Topic}", topic);
        }
    }

    /// <summary>
    /// 处理机器状态变更消息（如运行中→故障），更新注册表并推送给前端。
    /// 解析失败时静默忽略（状态消息非关键路径，不应影响主流程）。
    /// </summary>
    private async Task HandleStatusMessageAsync(string topic, string payload)
    {
        try
        {
            string machineId = ExtractMachineId(topic);
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);
            var status = new MachineStatusDto
            {
                MachineId     = machineId,
                Status        = msg.TryGetProperty("Status", out var s) ? s.GetString() ?? "Unknown" : "Unknown",
                LastHeartbeat = DateTimeOffset.UtcNow,
                IsSimulated   = msg.TryGetProperty("IsSimulated", out var sim) && sim.GetBoolean()
            };
            _registry.UpdateMachine(status);
            await _hub.Clients.Group($"machine:{machineId}").OnMachineStatusChanged(status);
        }
        catch { /* 忽略格式异常的状态消息，不影响主流程 */ }
    }

    /// <summary>
    /// 处理质量决策消息（来自边缘代理或中心服务器的质量判定结果）。
    /// 将决策推送给前端质量看板实时显示。
    /// </summary>
    private async Task HandleQualityDecisionAsync(string topic, string payload)
    {
        string machineId = ExtractMachineId(topic);
        try
        {
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);
            var dto = new QualityDecisionDto
            {
                MachineId    = machineId,
                Result       = msg.TryGetProperty("Result", out var r) ? r.GetString() ?? "Unknown" : "Unknown",
                CycleId      = msg.TryGetProperty("CycleId", out var cid) ? cid.GetInt64() : 0,
                DecisionTime = DateTimeOffset.UtcNow
            };
            // 推送质量决策给关注此机器的前端连接
            await _hub.Clients.Group($"machine:{machineId}").OnQualityDecision(dto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling quality decision from {Topic}", topic);
        }
    }

    /// <summary>
    /// 处理 SPC 报警消息，推送报警通知并更新机器报警计数。
    /// 报警会同时推送给：关注此机器的客户端 + 订阅工厂总览的客户端。
    /// 解析失败时静默忽略（SPC 报警解析失败不应阻断正常数据流）。
    /// </summary>
    private async Task HandleSpcAlarmAsync(string topic, string payload)
    {
        string machineId = ExtractMachineId(topic);
        try
        {
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);
            var alarm = new SpcAlarmDto
            {
                MachineId     = machineId,
                ParameterName = msg.TryGetProperty("ParameterName", out var pn) ? pn.GetString() ?? "" : "",
                Description   = msg.TryGetProperty("Description", out var desc) ? desc.GetString() ?? "" : "",
                DetectedAt    = DateTimeOffset.UtcNow
            };
            // 推送给关注此机器的客户端（机器详情页的 SPC 报警列表）
            await _hub.Clients.Group($"machine:{machineId}").OnSpcAlarm(alarm);
            // 同时推送给工厂总览页（全局报警提示）
            await _hub.Clients.Group("plant:overview").OnSpcAlarm(alarm);

            // 更新机器的活动报警计数
            var status = _registry.GetMachine(machineId);
            if (status != null)
            {
                status.ActiveAlarmCount++;
                _registry.UpdateMachine(status);
            }
        }
        catch { /* 忽略格式异常的 SPC 报警消息 */ }
    }

    /// <summary>
    /// 处理型腔压力实时波形数据（高频，约 10 次/秒）。
    /// 将压力点数组推送给订阅了"实时压力"频道（machine:{id}:live）的客户端。
    /// 解析失败时静默忽略（实时数据允许丢包，不影响历史数据完整性）。
    /// </summary>
    private async Task HandleLivePressureAsync(string topic, string payload)
    {
        string machineId = ExtractMachineId(topic);
        try
        {
            var msg = JsonSerializer.Deserialize<JsonElement>(payload);
            if (msg.TryGetProperty("Pressures", out var pressureArr))
            {
                // 将 JSON 数组转换为 float 数组（保留精度用于波形绘制）
                var pressures = pressureArr.EnumerateArray().Select(p => (float)p.GetDouble()).ToArray();
                // 推送给订阅实时压力的客户端（示波器页面）
                await _hub.Clients.Group($"machine:{machineId}:live")
                    .OnCavityPressureLive(machineId, pressures, DateTimeOffset.UtcNow);
            }
        }
        catch { /* 实时高频数据，允许丢包，解析失败直接忽略 */ }
    }

    /// <summary>
    /// 将 JSON 格式的周期消息数据映射为 CycleDto 对象。
    /// 支持三种输入：
    ///   1. cycle/raw 原始消息：不含质量字段，质量标为 "Pending"
    ///   2. cycle/enriched 加工后消息：质量来自 EdgeDecision
    ///   3. cycle/completed 旧版消息：质量直接在 QualityResult 字段中
    /// </summary>
    /// <param name="machineId">机器编号（从 MQTT 主题提取）</param>
    /// <param name="msg">原始周期数据 JSON</param>
    /// <param name="edgeDecision">边缘代理质量决策 JSON（可空，来自 cycle/raw 时为 null）</param>
    /// <returns>映射完成的 CycleDto 对象</returns>
    private static CycleDto MapToCycleDto(string machineId, JsonElement msg, JsonElement? edgeDecision)
    {
        string quality = "Pending"; // 新架构默认：原始数据不含质量，等待 EdgeAgent 发布
        var violations = new List<string>();
        int sortingBin = 0; // 0 表示尚未分拣

        if (edgeDecision.HasValue)
        {
            // 使用边缘代理的质量决策结果（最高优先级）
            quality = edgeDecision.Value.TryGetProperty("Result", out var r) ? r.GetString() ?? "Pending" : "Pending";
            sortingBin = quality == "Scrap" ? 2 : quality == "Suspect" ? 3 : quality == "Good" ? 1 : 0;
        }
        else if (msg.TryGetProperty("QualityResult", out var qr))
        {
            // 旧版兼容：消息中直接包含质量字段（cycle/completed）
            quality = qr.GetString() ?? "Pending";
            sortingBin = msg.TryGetProperty("SortingBin", out var sb) ? sb.GetInt32() : 0;
            if (msg.TryGetProperty("Violations", out var vArr) && vArr.ValueKind == JsonValueKind.Array)
                violations = vArr.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
        }
        // 否则保持默认 "Pending" + sortingBin=0（cycle/raw 原始数据，质量待定）

        // 提取各型腔压力特征值
        var cavities = new List<CavityFeatureDto>();
        if (msg.TryGetProperty("CavityFeatures", out var cArr) && cArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in cArr.EnumerateArray())
            {
                cavities.Add(new CavityFeatureDto
                {
                    CavityNumber          = GetInt(c, "CavityNumber"),
                    PeakPressureBar       = GetDouble(c, "PeakPressureBar"),
                    TimeToPeakMs          = GetDouble(c, "TimeToPeakMs"),
                    AreaUnderCurveBarMs   = GetDouble(c, "AreaUnderCurveBarMs"),
                    FillTimeMs            = GetDouble(c, "FillTimeMs"),
                    GateFreezingTimeMs    = GetDouble(c, "GateFreezingTimeMs")
                });
            }
        }

        // 构建完整 CycleDto 对象（所有工艺参数 + 质量结果 + 型腔特征）
        return new CycleDto
        {
            CycleId             = msg.TryGetProperty("CycleId", out var cid) ? cid.GetInt64() : 0,
            MachineId           = machineId,
            MoldId              = msg.TryGetProperty("MoldId", out var mid) ? mid.GetString() ?? "" : "",
            CycleNumber         = GetInt(msg, "CycleNumber"),
            CycleStartTime      = msg.TryGetProperty("CycleStartTime", out var st) ? st.GetDateTimeOffset() : DateTimeOffset.UtcNow,
            CycleTimeSeconds    = GetDouble(msg, "CycleTimeSeconds"),
            InjectionPressureBar= GetDouble(msg, "InjectionPressureBar"),
            InjectionSpeedMmS   = GetDouble(msg, "InjectionSpeedMmS"),
            PackingPressureBar  = GetDouble(msg, "PackingPressureBar"),
            PackingTimeS        = GetDouble(msg, "PackingTimeS"),
            CoolingTimeS        = GetDouble(msg, "CoolingTimeS"),
            CushionMm           = GetDouble(msg, "CushionMm"),
            NozzleTempDegC      = GetDouble(msg, "NozzleTempDegC"),
            MoldTempFixedDegC   = GetDouble(msg, "MoldTempFixedDegC"),
            MoldTempMovingDegC  = GetDouble(msg, "MoldTempMovingDegC"),
            ShotWeightG         = GetDouble(msg, "ShotWeightG"),
            QualityResult       = quality,
            SortingBin          = sortingBin,
            Violations          = violations,
            CavityFeatures      = cavities
        };
    }

    /// <summary>
    /// 从 MQTT 主题字符串中提取机器编号。
    /// 主题格式：molding/{machineId}/...，取第二段（索引 1）。
    /// 若主题格式异常，返回 "UNKNOWN"。
    /// </summary>
    /// <param name="topic">MQTT 主题字符串，例如 "molding/IMM-01/cycle/completed"</param>
    /// <returns>机器编号，例如 "IMM-01"</returns>
    private static string ExtractMachineId(string topic)
    {
        var parts = topic.Split('/');
        return parts.Length > 1 ? parts[1] : "UNKNOWN";
    }

    /// <summary>安全读取 JSON 字段的 double 值，字段不存在或非数字时返回 0</summary>
    private static double GetDouble(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0 : 0;

    /// <summary>安全读取 JSON 字段的 int 值，字段不存在或非数字时返回 0</summary>
    private static int GetInt(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) ? v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0 : 0;

    /// <summary>
    /// 优雅停止：关闭 MQTT 客户端或内嵌 Broker，释放网络资源。
    /// 由 .NET 托管服务框架在应用关闭时自动调用。
    /// </summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // 关闭外部订阅客户端
        if (_client?.IsConnected == true)
            await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), cancellationToken);
        // 关闭内嵌 Broker
        if (_server != null)
            await _server.StopAsync();
        await base.StopAsync(cancellationToken);
    }
}
