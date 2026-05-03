using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;

namespace MoldingPara.Infrastructure.Mqtt;

/// <summary>
/// MQTT 客户端服务接口，定义连接、发布、订阅等核心操作。
/// 边缘代理和服务器通过此接口与 MQTT Broker 通信，实现解耦。
/// </summary>
public interface IMqttClientService
{
    /// <summary>当前是否已连接到 MQTT Broker（true=已连接，false=未连接/断开）</summary>
    bool IsConnected { get; }

    /// <summary>
    /// 异步连接到 MQTT Broker。
    /// 使用 MqttConfig 中配置的地址、端口和认证信息建立持久会话（CleanSession=false）。
    /// </summary>
    /// <param name="ct">取消令牌，用于取消连接操作</param>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>断开与 MQTT Broker 的连接，释放网络资源</summary>
    Task DisconnectAsync();

    /// <summary>
    /// 向指定主题发布消息。
    /// 若当前未连接则记录警告日志并跳过发送（不抛出异常）。
    /// </summary>
    /// <param name="topic">目标 MQTT 主题，例如 "molding/IMM-01/cycle/completed"</param>
    /// <param name="payload">消息正文（UTF-8 字符串，通常为 JSON）</param>
    /// <param name="qos">服务质量等级：AtMostOnce(0)/AtLeastOnce(1)/ExactlyOnce(2)，默认为 1</param>
    /// <param name="retain">是否保留消息，true 时 Broker 会缓存最新消息给新订阅者</param>
    /// <param name="ct">取消令牌</param>
    Task PublishAsync(string topic, string payload, MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce, bool retain = false, CancellationToken ct = default);

    /// <summary>
    /// 订阅指定主题，并注册消息处理回调函数。
    /// 同一主题过滤器只保留最后注册的 handler（覆盖策略）。
    /// </summary>
    /// <param name="topicFilter">主题过滤器，支持 MQTT 通配符（+匹配单层，#匹配多层）</param>
    /// <param name="handler">收到消息时的异步回调函数，参数为（主题, 消息正文）</param>
    /// <param name="qos">订阅服务质量等级，默认为 1（至少一次）</param>
    Task SubscribeAsync(string topicFilter, Func<string, string, Task> handler, MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce);

    /// <summary>
    /// 取消订阅指定主题，并移除对应的消息处理回调。
    /// </summary>
    /// <param name="topicFilter">之前订阅时使用的主题过滤器</param>
    Task UnsubscribeAsync(string topicFilter);
}

/// <summary>
/// MQTT 客户端服务实现类，封装 MQTTnet 库的底层操作。
/// 功能包括：连接管理、消息发布、主题订阅、通配符匹配、自动断线重连。
/// 注册为单例（Singleton），整个应用程序生命周期共享同一个 MQTT 连接。
/// </summary>
public class MqttClientService : IMqttClientService, IAsyncDisposable
{
    private readonly MqttConfig _config;                                      // MQTT 连接配置
    private readonly ILogger<MqttClientService> _logger;                     // 日志记录器
    private readonly IMqttClient _client;                                    // MQTTnet 底层客户端
    private readonly Dictionary<string, Func<string, string, Task>> _handlers = new(); // 主题→回调映射表
    private bool _disposed;                                                  // 是否已释放，用于防止重连时再次重试

    /// <summary>当前是否已与 Broker 保持连接</summary>
    public bool IsConnected => _client.IsConnected;

    /// <summary>
    /// 构造函数，初始化 MQTT 客户端并注册断连/收消息事件处理器。
    /// </summary>
    /// <param name="config">MQTT 配置（从 IOptions 注入）</param>
    /// <param name="logger">日志记录器</param>
    public MqttClientService(IOptions<MqttConfig> config, ILogger<MqttClientService> logger)
    {
        _config = config.Value;
        _logger = logger;
        // 创建 MQTTnet 工厂并生成客户端实例
        var factory = new MqttFactory();
        _client = factory.CreateMqttClient();
        // 注册收到消息时的事件处理器
        _client.ApplicationMessageReceivedAsync += OnMessageReceivedAsync;
        // 注册断线时的事件处理器（用于自动重连）
        _client.DisconnectedAsync += OnDisconnectedAsync;
    }

    /// <summary>
    /// 连接到 MQTT Broker，建立持久会话（CleanSession=false）。
    /// CleanSession=false 确保断线重连后，QoS 1/2 的离线消息不会丢失。
    /// </summary>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        // 若配置未指定 ClientId，则自动生成唯一标识（格式：edge-{32位十六进制GUID}）
        var clientId = string.IsNullOrEmpty(_config.ClientId)
            ? $"edge-{Guid.NewGuid():N}"
            : _config.ClientId;

        // 构建 MQTT 连接选项
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(_config.BrokerHost, _config.BrokerPort)    // 指定 Broker 地址和端口
            .WithClientId(clientId)                                     // 设置客户端唯一 ID
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(_config.KeepAliveSeconds)) // 心跳间隔
            .WithCleanSession(false) // 持久会话：断线重连后恢复 QoS 1/2 未送达消息
            .Build();

        _logger.LogInformation("Connecting to MQTT broker {Host}:{Port} as {ClientId}",
            _config.BrokerHost, _config.BrokerPort, clientId);

        await _client.ConnectAsync(options, ct);
        _logger.LogInformation("MQTT connected successfully");
    }

    /// <summary>主动断开 MQTT 连接，向 Broker 发送 DISCONNECT 包</summary>
    public async Task DisconnectAsync()
    {
        await _client.DisconnectAsync();
    }

    /// <summary>
    /// 向指定主题发布 UTF-8 编码的字符串消息。
    /// 若当前未连接则记录警告并直接返回（不阻塞，不抛异常）。
    /// </summary>
    public async Task PublishAsync(string topic, string payload,
        MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce,
        bool retain = false, CancellationToken ct = default)
    {
        // 未连接时跳过发送，记录警告（消息会丢失，调用方需自行处理重发逻辑）
        if (!_client.IsConnected)
        {
            _logger.LogWarning("MQTT not connected, cannot publish to {Topic}", topic);
            return;
        }

        // 构建 MQTT 消息：主题、有效载荷（UTF-8 字节）、QoS 等级、是否保留
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(Encoding.UTF8.GetBytes(payload))
            .WithQualityOfServiceLevel(qos)
            .WithRetainFlag(retain)
            .Build();

        await _client.PublishAsync(message, ct);
    }

    /// <summary>
    /// 订阅主题并注册消息处理回调。
    /// 同一过滤器再次订阅会覆盖旧的 handler。
    /// </summary>
    public async Task SubscribeAsync(string topicFilter, Func<string, string, Task> handler,
        MqttQualityOfServiceLevel qos = MqttQualityOfServiceLevel.AtLeastOnce)
    {
        // 保存 handler 到本地字典，用于接收消息时分发
        _handlers[topicFilter] = handler;
        // 向 Broker 发送 SUBSCRIBE 请求
        await _client.SubscribeAsync(topicFilter, qos);
        _logger.LogDebug("Subscribed to MQTT topic: {Topic}", topicFilter);
    }

    /// <summary>取消订阅主题并移除本地 handler</summary>
    public async Task UnsubscribeAsync(string topicFilter)
    {
        _handlers.Remove(topicFilter);
        await _client.UnsubscribeAsync(topicFilter);
    }

    /// <summary>
    /// 内部方法：收到 MQTT 消息时触发，遍历所有注册的 handler 进行主题匹配和分发。
    /// 支持 MQTT 通配符（+ 和 #）的模糊匹配。
    /// </summary>
    private async Task OnMessageReceivedAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        // 提取主题名称
        string topic = e.ApplicationMessage.Topic;
        // 将消息有效载荷从字节数组转换为 UTF-8 字符串
        var seg = e.ApplicationMessage.PayloadSegment;
        string payload = seg.Count > 0
            ? Encoding.UTF8.GetString(seg.Array!, seg.Offset, seg.Count)
            : string.Empty;

        // 遍历所有已注册的订阅过滤器，匹配到则调用对应的处理回调
        foreach (var (filter, handler) in _handlers)
        {
            if (TopicMatchesFilter(topic, filter))
            {
                try { await handler(topic, payload); }
                catch (Exception ex) { _logger.LogError(ex, "Error in MQTT message handler for topic {Topic}", topic); }
            }
        }
    }

    /// <summary>
    /// 内部方法：断线事件处理器。
    /// 等待配置的重连延迟后，自动尝试重新连接到 Broker。
    /// 若服务正在关闭（_disposed=true），则跳过重连。
    /// </summary>
    private async Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        _logger.LogWarning("MQTT disconnected: {Reason}", e.ReasonString);
        // 若正在正常关闭（DisposeAsync 已调用），则不再重连
        if (_disposed) return;

        // 等待配置的延迟时间，避免立即重连给 Broker 造成冲击
        await Task.Delay(TimeSpan.FromSeconds(_config.ReconnectDelaySeconds));
        try
        {
            await _client.ReconnectAsync();
            _logger.LogInformation("MQTT reconnected successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MQTT reconnect failed");
        }
    }

    /// <summary>
    /// 静态辅助方法：检查实际到来的消息主题是否匹配订阅的主题过滤器。
    /// 实现 MQTT 标准通配符匹配规则：
    ///   精确匹配：filter == topic
    ///   # 通配符：匹配以指定前缀开头的所有层级（例如 "molding/#" 匹配所有 molding/ 主题）
    ///   + 通配符：匹配单层任意字符（例如 "molding/+/status" 匹配任意机器的 status 主题）
    /// </summary>
    /// <param name="topic">实际收到消息的主题字符串</param>
    /// <param name="filter">订阅时使用的主题过滤器（可能含通配符）</param>
    /// <returns>true 表示匹配，false 表示不匹配</returns>
    private static bool TopicMatchesFilter(string topic, string filter)
    {
        // 精确匹配：过滤器与主题完全相同
        if (filter == topic) return true;

        // # 多层通配符：过滤器以 # 结尾，检查主题是否以 # 前缀开头
        if (filter.EndsWith("#"))
        {
            string prefix = filter[..^1]; // 去掉末尾的 #
            return topic.StartsWith(prefix);
        }

        // + 单层通配符：按 / 分割两者，逐层比较
        if (filter.Contains('+'))
        {
            var filterParts = filter.Split('/');
            var topicParts = topic.Split('/');
            // 层数不同则不匹配
            if (filterParts.Length != topicParts.Length) return false;
            // 逐层比较：过滤器层为 + 时跳过（任意匹配），否则要求完全相同
            return filterParts.Zip(topicParts).All(p => p.First == "+" || p.First == p.Second);
        }

        return false;
    }

    /// <summary>
    /// 异步释放资源：标记已销毁状态（防止重连），主动断开连接，释放底层客户端。
    /// 应在应用程序关闭时由 DI 容器自动调用。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true; // 先设置标志，防止断线回调触发无效重连
        if (_client.IsConnected)
            await _client.DisconnectAsync();
        _client.Dispose();
    }
}
