using MoldingPara.Domain.Entities.Mold;
using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.Machine;

/// <summary>
/// 注塑机实体（领域聚合根）。
/// 代表系统中的一台物理注塑机，包含机器的标识信息、运行状态、
/// 硬件规格、当前安装的模具，以及与边缘代理的连接信息。
/// 系统支持500+台机器同时在线（见项目概述），每台机器对应一个此实体实例。
/// 此实体存储在中心服务器数据库，由边缘代理通过MQTT心跳定期更新状态。
/// </summary>
public class InjectionMachine
{
    /// <summary>机器唯一标识符，全局唯一，格式如"M001"或"PLANT-A-LINE3-01"。
    /// 是所有生产数据（InjectionCycle、QualityDecision等）的关联外键。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>机器显示名称，人类可读的友好名称，如"3#注塑机"或"一车间精密机-A"，显示在HMI看板上。</summary>
    public string MachineName { get; set; } = string.Empty;

    /// <summary>所在车间/区域名称，如"一车间A区"，用于看板的地图视图和按区域聚合统计。</summary>
    public string PlantArea { get; set; } = string.Empty;

    /// <summary>所在生产线标识，如"Line-3"，同一条线上的机器共享某些物料和质量数据。</summary>
    public string Line { get; set; } = string.Empty;

    /// <summary>当前安装模具的型腔数量，与 MoldInfo.CavityCount 同步。
    /// 影响每个周期产生的 CavityPressureRecord 数量。</summary>
    public int CavityCount { get; set; } = 1;

    /// <summary>机器当前运行状态（空闲/运行/警告/故障等），由边缘代理通过MQTT实时更新。</summary>
    public MachineStatus Status { get; set; } = MachineStatus.Unknown;

    /// <summary>机器当前操作模式（全自动/半自动/手动/设置），影响质量数据是否计入统计。</summary>
    public MachineMode Mode { get; set; } = MachineMode.Auto;

    /// <summary>机器的硬件技术规格（锁模力、螺杆直径、最大注射压力等固定参数）。</summary>
    public MachineSpec Spec { get; set; } = new();

    /// <summary>当前安装在机器上的模具信息（含型腔规格和维护记录）。
    /// null 表示机器当前未装模具（换模中）。</summary>
    public MoldInfo? ActiveMold { get; set; }

    /// <summary>最后一次收到边缘代理心跳的时间（UTC）。
    /// 若当前时间与此值相差超过30秒，说明边缘代理或机器网络可能离线。</summary>
    public DateTimeOffset LastHeartbeat { get; set; }

    /// <summary>负责此机器的边缘代理ID（对应 EdgeAgent 实例的唯一标识）。
    /// 一个边缘代理通常管理同一网段内的1~10台注塑机。</summary>
    public string EdgeAgentId { get; set; } = string.Empty;

    /// <summary>机器控制器的IP地址，边缘代理通过此地址建立OPC-UA或Modbus TCP连接。</summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>OPC-UA服务器端点地址，格式如"opc.tcp://192.168.1.10:4840"。
    /// 空字符串表示使用Modbus或模拟器连接模式。</summary>
    public string OpcUaEndpoint { get; set; } = string.Empty;

    /// <summary>是否为模拟机器。true 表示此机器由 MoldingPara.Simulator 虚拟生成，
    /// 用于开发测试和系统演示，不对应真实硬件。</summary>
    public bool IsSimulated { get; set; }

    /// <summary>机器记录在系统中的创建时间（UTC），即首次录入系统的时间。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>机器信息最后修改时间（UTC），如修改了IP地址、模具或规格参数时更新。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
