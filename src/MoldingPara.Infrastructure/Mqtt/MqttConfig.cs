namespace MoldingPara.Infrastructure.Mqtt;

/// <summary>
/// MQTT 客户端连接配置，从 appsettings.json 的 "Mqtt" 节读取。
/// 适用于边缘代理和中心服务器中所有需要连接 MQTT Broker 的场景。
/// 使用 IOptions&lt;MqttConfig&gt; 注入到需要的服务中。
/// </summary>
public class MqttConfig
{
    /// <summary>MQTT Broker 的主机地址，可以是 IP 地址或域名，默认为本机 "localhost"</summary>
    public string BrokerHost { get; set; } = "localhost";

    /// <summary>MQTT Broker 的监听端口，标准端口为 1883（未加密），TLS 为 8883</summary>
    public int BrokerPort { get; set; } = 1883;

    /// <summary>
    /// MQTT 客户端唯一标识符。同一 Broker 上不能有两个相同的 ClientId。
    /// 为空时系统自动生成（格式：edge-{GUID}），建议生产环境手动配置固定值。
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>MQTT 认证用户名（Broker 开启认证时必填）</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>MQTT 认证密码（Broker 开启认证时必填）</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// 心跳保活间隔（秒）：客户端定期向 Broker 发送 PINGREQ 心跳包，
    /// 防止长时间无消息时连接被网络设备（防火墙/NAT）断开。默认 30 秒。
    /// </summary>
    public int KeepAliveSeconds { get; set; } = 30;

    /// <summary>
    /// 断线重连等待时间（秒）：检测到断线后等待此时长再尝试重连，
    /// 避免网络波动时立即重连造成 Broker 压力。默认 5 秒。
    /// </summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

    /// <summary>
    /// 最大重连尝试次数：0 表示无限次重连（推荐生产环境使用），
    /// 大于 0 时超过次数后放弃重连并记录错误日志。
    /// </summary>
    public int MaxReconnectAttempts { get; set; } = 0; // 0 = 无限重连
}
