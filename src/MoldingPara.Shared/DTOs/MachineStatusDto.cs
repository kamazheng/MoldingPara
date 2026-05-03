namespace MoldingPara.Shared.DTOs;

/// <summary>
/// 注塑机状态数据传输对象（DTO）。
/// 用于在服务器 API 和前端看板之间传递单台机器的实时状态信息。
/// 数据来源：MQTT 心跳消息 + 周期完成消息的累计统计。
/// </summary>
public class MachineStatusDto
{
    /// <summary>机器唯一编号，例如 "IMM-01"，与 MQTT 主题中的 machineId 一致</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>机器显示名称，例如 "1号注塑机（海天200T）"，用于前端友好展示</summary>
    public string MachineName { get; set; } = string.Empty;

    /// <summary>所在车间区域，例如 "A区"、"东车间"，用于产线地图分组</summary>
    public string PlantArea { get; set; } = string.Empty;

    /// <summary>
    /// 机器当前运行状态：
    /// "Running"  = 正在生产
    /// "Idle"     = 空闲（未生产）
    /// "Fault"    = 故障停机
    /// "Offline"  = 失联（心跳超时）
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 运行模式：
    /// "Auto"   = 全自动生产
    /// "Semi"   = 半自动（需人工取件）
    /// "Manual" = 手动调试模式
    /// </summary>
    public string Mode { get; set; } = string.Empty;

    /// <summary>模具型腔数量，例如 4 表示一模四穴，每次注射生产 4 个零件</summary>
    public int CavityCount { get; set; }

    /// <summary>今日总注射次数（模次），从每天零点清零</summary>
    public int TotalShotsToday { get; set; }

    /// <summary>今日合格品注射次数</summary>
    public int GoodShotsToday { get; set; }

    /// <summary>当前合格率（百分比，0～100），例如 98.5 表示 98.5% 合格</summary>
    public double GoodRatePct { get; set; }

    /// <summary>
    /// 设备综合效率 OEE（百分比，0～100）。
    /// OEE = 可用率 × 性能率 × 合格率，100% 为理想状态，通常工厂目标 ≥ 85%。
    /// </summary>
    public double OeePct { get; set; }

    /// <summary>上一次周期的实际周期时间（秒）</summary>
    public double CurrentCycleTimeS { get; set; }

    /// <summary>标准（目标）周期时间（秒），用于 OEE 性能率计算</summary>
    public double NominalCycleTimeS { get; set; }

    /// <summary>当前活动报警数量（未确认的报警条数）</summary>
    public int ActiveAlarmCount { get; set; }

    /// <summary>最近一次周期完成的时间，用于检测机器是否停产</summary>
    public DateTimeOffset LastCycleTime { get; set; }

    /// <summary>最近一次收到心跳的时间，超过阈值则判定为离线</summary>
    public DateTimeOffset LastHeartbeat { get; set; }

    /// <summary>是否为模拟器产生的虚拟数据（true=模拟，false=真实硬件）</summary>
    public bool IsSimulated { get; set; }

    /// <summary>当前安装的模具编号，例如 "MOLD-A001"</summary>
    public string ActiveMoldId { get; set; } = string.Empty;

    /// <summary>当前安装的模具名称，例如 "手机壳A面模具"，用于前端友好展示</summary>
    public string ActiveMoldName { get; set; } = string.Empty;
}
