namespace MoldingPara.Shared.Messages;

/// <summary>
/// 边缘代理心跳消息，定期（默认每 30 秒）通过 MQTT 发送到中心服务器。
/// 服务器通过心跳消息判断边缘代理是否在线，并更新设备状态看板。
/// 若超时未收到心跳，服务器会将对应机器标记为"离线"或"失联"。
/// </summary>
public class HeartbeatMessage
{
    /// <summary>注塑机编号，例如 "IMM-01"，标识心跳来自哪台机器</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>
    /// 边缘代理节点编号，例如 "EDGE-SERVER01"。
    /// 一个边缘代理可以同时管理多台注塑机。
    /// </summary>
    public string EdgeAgentId { get; set; } = string.Empty;

    /// <summary>机器当前状态，如 "Running"（运行中）、"Idle"（空闲）、"Fault"（故障）</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>本班已完成的注射次数（模次），从班次开始时清零</summary>
    public int ShotsThisShift { get; set; }

    /// <summary>本班合格品率（百分比，0～100），例如 98.5 表示 98.5% 合格</summary>
    public double GoodRatePct { get; set; }

    /// <summary>心跳发送时间（UTC），服务器用此字段计算最后在线时间</summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>是否为模拟器产生的数据（true=模拟数据，false=真实硬件数据）</summary>
    public bool IsSimulated { get; set; }
}
