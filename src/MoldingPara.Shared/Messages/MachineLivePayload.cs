namespace MoldingPara.Shared.Messages;

/// <summary>
/// 机器级工艺参数实时数据包，对应 MQTT 主题 molding/{machineId}/machine/live。
/// 与 PressureLivePayload（型腔压力）互补，承载注塑机机器侧的时间序列参数，
/// 如注射压力（液压/喷嘴侧）、注射速度（螺杆前进速率）、螺杆位置等。
///
/// 设计与 PressureLivePayload 采用相同的分块传输策略：
///   - 数据以 100Hz 降采样后按 10 点/块发送
///   - IsFirst/IsLast 用于客户端缓冲区管理
///   - TimeOffsets 提供精确的时间轴对齐（与型腔压力共享同一时间基准）
///
/// 示波器使用方式：每个参数作为独立通道，与型腔压力通道垂直堆叠，
/// 共享统一时间轴，方便用户观察注射周期内各参数的时序关系。
/// </summary>
public class MachineLivePayload
{
    /// <summary>
    /// 参数名称标识，用于在示波器中创建和路由到正确的通道。
    /// 标准参数名：
    ///   "InjPressure" — 注射压力/液压压力（Bar）
    ///   "InjSpeed"    — 注射速度/螺杆前进速率（mm/s）
    ///   "ScrewPos"    — 螺杆位置（mm）
    /// </summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>参数单位（如"Bar"、"mm/s"、"mm"），用于Y轴标签显示</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>周期唯一ID，与同一周期的 PressureLivePayload 使用相同值，确保时间对齐</summary>
    public long CycleId { get; set; }

    /// <summary>当前数据块序号（从0开始），用于有序拼接</summary>
    public int ChunkIndex { get; set; }

    /// <summary>是否为本周期的第一个数据块（客户端收到时清空历史缓冲区）</summary>
    public bool IsFirst { get; set; }

    /// <summary>是否为本周期的最后一个数据块</summary>
    public bool IsLast { get; set; }

    /// <summary>参数值数组，与 TimeOffsets 一一对应</summary>
    public double[] Values { get; set; } = Array.Empty<double>();

    /// <summary>每个采样点相对于周期开始的时间偏移（ms），与型腔压力共享同一时间基准</summary>
    public float[] TimeOffsets { get; set; } = Array.Empty<float>();

    /// <summary>当前注射工艺阶段名称（如"Inject"、"Pack"、"Cool"等）</summary>
    public string Phase { get; set; } = string.Empty;

    /// <summary>数据包发布时间戳（ISO 8601）</summary>
    public string Timestamp { get; set; } = string.Empty;
}
