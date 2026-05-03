namespace MoldingPara.EdgeAgent.Configuration;

/// <summary>
/// 边缘代理（EdgeAgent）的运行配置，从 appsettings.json 的 "EdgeAgent" 节读取。
/// 边缘代理是部署在车间本地服务器上的进程，负责实时质量判定和分拣控制，
/// 即使与中心服务器网络中断也能独立运行。
/// </summary>
public class EdgeAgentConfig
{
    /// <summary>
    /// 边缘代理节点唯一标识符，默认为 "EDGE-{计算机名}"。
    /// 生产环境中建议手动配置，例如 "EDGE-WORKSHOP-A"，
    /// 便于在中心服务器上识别数据来源。
    /// </summary>
    public string AgentId { get; set; } = $"EDGE-{Environment.MachineName}";

    /// <summary>
    /// 此边缘代理负责管理的注塑机编号列表。
    /// 例如 ["IMM-01", "IMM-02", "IMM-03"]，代理只订阅这些机器的 MQTT 消息。
    /// 一台边缘服务器通常管理 5～20 台注塑机。
    /// </summary>
    public List<string> AssignedMachines { get; set; } = new();

    /// <summary>MQTT Broker 的主机地址，通常为车间局域网内的服务器 IP，例如 "192.168.1.100"</summary>
    public string MqttBrokerHost { get; set; } = "localhost";

    /// <summary>MQTT Broker 端口，标准端口为 1883</summary>
    public int MqttBrokerPort { get; set; } = 1883;

    /// <summary>MQTT 认证用户名（Broker 开启认证时填写）</summary>
    public string MqttUsername { get; set; } = string.Empty;

    /// <summary>MQTT 认证密码</summary>
    public string MqttPassword { get; set; } = string.Empty;

    /// <summary>
    /// 本地 SQLite 缓冲数据库最大消息数量。
    /// 超出此数量时会删除最旧的消息，防止磁盘撑满。
    /// 默认 10000 条，约对应几小时的生产数据。
    /// </summary>
    public int LocalBufferMaxMessages { get; set; } = 10000;

    /// <summary>
    /// 分拣命令的默认延迟时间（毫秒）：从质量判定完成到向机器发出分拣指令的等待时长。
    /// 此延迟用于等待机械动作就绪，默认 200ms，需根据实际机器型号调整。
    /// </summary>
    public int SortingCommandDelayMs { get; set; } = 200;

    /// <summary>
    /// 心跳发布间隔（秒）：边缘代理定期向服务器发送心跳的时间间隔。
    /// 默认 30 秒，服务器超过 90 秒（3倍间隔）未收到心跳则标记为离线。
    /// </summary>
    public int HeartbeatIntervalSeconds { get; set; } = 30;

    /// <summary>
    /// SPC 滚动窗口大小（数据点数量）：SPC 引擎保留最近 N 个周期的数据用于统计计算。
    /// 默认 100 个周期，约对应 30～60 分钟的生产数据。
    /// 窗口越大统计越稳定，但对新工艺的响应越慢。
    /// </summary>
    public int SpcWindowSize { get; set; } = 100;

    /// <summary>是否启用本地 SPC 检测（true=启用，false=禁用）。禁用时不进行统计过程控制分析。</summary>
    public bool EnableLocalSpc { get; set; } = true;

    /// <summary>是否启用自动分拣命令（true=启用，false=仅记录不发送分拣命令）。调试阶段可设为 false。</summary>
    public bool EnableAutoSorting { get; set; } = true;

    /// <summary>
    /// 本地 SQLite 数据库连接字符串。
    /// 默认在当前工作目录创建 edge-buffer.db 文件，存储离线消息缓存和参考曲线。
    /// </summary>
    public string SqliteConnectionString { get; set; } = "Data Source=edge-buffer.db";
}
