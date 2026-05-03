namespace MoldingPara.Shared.Messages;

/// <summary>
/// MQTT 主题（Topic）常量和生成方法的统一定义类。
/// 所有项目（模拟器、边缘代理、服务器）均使用此类来保证主题字符串的一致性，
/// 避免因手写字符串拼写错误导致消息路由失败。
///
/// 主题命名规则：molding/{machineId}/{功能}/{子功能}
/// 方向说明：
///   边缘 → 服务器：设备上报数据（周期、心跳、状态、质量、SPC、实时压力）
///   服务器 → 边缘：服务器下发指令（分拣命令、配置更新、限值更新）
/// </summary>
public static class MqttTopics
{
    // ── 边缘 → 服务器（上行数据）────────────────────────────────────────────────

    /// <summary>
    /// 原始周期数据主题：模拟器（或真实 DAQ）每完成一个注射周期，发布原始工艺参数和型腔压力特征。
    /// 不包含质量判定、分拣、违规等"判断"信息——这些由 EdgeAgent 负责。
    /// 示例：molding/IMM-01/cycle/raw
    /// </summary>
    public static string CycleRaw(string machineId) => $"molding/{machineId}/cycle/raw";

    /// <summary>
    /// 【已废弃】旧版周期完成主题，包含质量判定信息。
    /// 新架构中模拟器发布到 cycle/raw，EdgeAgent 发布到 quality/decision。
    /// 保留此方法仅为向后兼容，新代码请使用 CycleRaw。
    /// </summary>
    [Obsolete("使用 CycleRaw 替代。模拟器不再发布质量判定结果。")]
    public static string CycleCompleted(string machineId) => $"molding/{machineId}/cycle/completed";

    /// <summary>
    /// 机器状态主题：发布机器运行状态变更（运行/空闲/故障）。
    /// 示例：molding/IMM-01/status
    /// </summary>
    public static string MachineStatus(string machineId) => $"molding/{machineId}/status";

    /// <summary>
    /// 心跳主题：边缘代理定时发布心跳，证明自身在线。
    /// 示例：molding/IMM-01/heartbeat
    /// </summary>
    public static string Heartbeat(string machineId) => $"molding/{machineId}/heartbeat";

    /// <summary>
    /// 质量决策主题：边缘代理完成本地质量判定后，将结果发布到此主题。
    /// 示例：molding/IMM-01/quality/decision
    /// </summary>
    public static string QualityDecision(string machineId) => $"molding/{machineId}/quality/decision";

    /// <summary>
    /// SPC 报警主题：当统计过程控制检测到异常（失控）时，发布报警消息。
    /// 示例：molding/IMM-01/spc/alarm
    /// </summary>
    public static string SpcAlarm(string machineId) => $"molding/{machineId}/spc/alarm";

    /// <summary>
    /// 型腔压力实时数据主题：高频（约 100ms 间隔）推送型腔压力原始数据，
    /// 供示波器界面实时显示，使用 QoS 0（允许丢包）。
    /// 示例：molding/IMM-01/cavity/pressure/live
    /// </summary>
    public static string CavityPressureLive(string machineId) => $"molding/{machineId}/cavity/pressure/live";

    /// <summary>
    /// 机器级工艺参数实时数据主题：高频推送注射压力、注射速度等机器参数，
    /// 与型腔压力流共享同一时间基准和分块策略，供示波器多通道对齐显示。
    /// 示例：molding/IMM-01/machine/live
    /// </summary>
    public static string MachineLive(string machineId) => $"molding/{machineId}/machine/live";

    /// <summary>
    /// 加工后周期数据主题：边缘代理将原始周期数据与质量决策合并后转发到此主题，
    /// 供中心服务器存储和汇总分析。包含 OriginalPayload + EdgeDecision。
    /// 示例：molding/IMM-01/cycle/enriched
    /// </summary>
    public static string CycleEnriched(string machineId) => $"molding/{machineId}/cycle/enriched";

    /// <summary>
    /// 边缘代理心跳主题：每个边缘代理定期（默认30秒）发布心跳，报告自身在线状态。
    /// 注意此主题前缀为 "edge/" 而非 "molding/"，因为代理可能管理多台机器。
    /// 示例：edge/EDGE-01/heartbeat
    /// </summary>
    public static string EdgeHeartbeat(string agentId) => $"edge/{agentId}/heartbeat";

    /// <summary>
    /// 边缘代理配置更新主题：服务器向特定边缘代理下发监控配置（限值、算法参数等）。
    /// 示例：edge/EDGE-01/config/update
    /// </summary>
    public static string EdgeConfigUpdate(string agentId) => $"edge/{agentId}/config/update";

    // ── 服务器 → 边缘（下行指令）────────────────────────────────────────────────

    /// <summary>
    /// 分拣命令主题：服务器（或边缘代理自身）向机器发送产品分拣指令。
    /// 示例：molding/IMM-01/command/sort
    /// </summary>
    public static string SortingCommand(string machineId) => $"molding/{machineId}/command/sort";

    /// <summary>
    /// 配置更新主题：服务器向特定边缘代理下发监控配置参数（限值、算法参数等）。
    /// 示例：molding/IMM-01/config/update
    /// </summary>
    public static string ConfigUpdate(string machineId) => $"molding/{machineId}/config/update";

    /// <summary>
    /// 限值更新主题：服务器向边缘代理下发最新的质量监控上下限。
    /// 示例：molding/IMM-01/limits/update
    /// </summary>
    public static string LimitsUpdate(string machineId) => $"molding/{machineId}/limits/update";

    // ── 通配符主题（服务器端订阅使用）───────────────────────────────────────────
    // MQTT 通配符说明：
    //   + 匹配单层（一个斜杠之间的任意字符串）
    //   # 匹配多层（后面所有路径）

    /// <summary>订阅所有机器的原始周期数据（服务器端使用）</summary>
    public const string AllCyclesRaw = "molding/+/cycle/raw";

    /// <summary>订阅所有机器的型腔压力实时流</summary>
    public const string AllCavityPressureLive = "molding/+/cavity/pressure/live";

    /// <summary>【已废弃】旧版通配符，新代码请使用 AllCyclesRaw</summary>
    [Obsolete("使用 AllCyclesRaw 替代")]
    public const string AllCyclesCompleted = "molding/+/cycle/completed";

    /// <summary>订阅所有机器的状态消息</summary>
    public const string AllMachineStatus = "molding/+/status";

    /// <summary>订阅所有机器的心跳消息</summary>
    public const string AllHeartbeats = "molding/+/heartbeat";

    /// <summary>订阅所有机器的质量决策消息</summary>
    public const string AllQualityDecisions = "molding/+/quality/decision";

    /// <summary>订阅所有机器的 SPC 报警消息</summary>
    public const string AllSpcAlarms = "molding/+/spc/alarm";

    /// <summary>订阅所有机器的实时机器参数流</summary>
    public const string AllMachineLive = "molding/+/machine/live";

    /// <summary>订阅所有机器的加工后周期数据</summary>
    public const string AllCyclesEnriched = "molding/+/cycle/enriched";

    /// <summary>订阅所有边缘代理的心跳</summary>
    public const string AllEdgeHeartbeats = "edge/+/heartbeat";

    /// <summary>订阅所有注塑相关消息（molding/ 前缀下的全部主题），服务器通用监听使用</summary>
    public const string AllMolding = "molding/#";
}
