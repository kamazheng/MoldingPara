namespace MoldingPara.Shared.Messages;

/// <summary>
/// 原始周期数据消息（Raw Cycle Message）。
/// 由注塑机模拟器（或真实硬件 DAQ 系统）在每个注射周期结束后发布到 MQTT。
///
/// 设计原则（关注点分离）：
///   - 此消息只包含"事实"——机器工艺参数和型腔压力特征值
///   - 不包含任何"判断"——质量结果、分拣决定、违规列表等由 EdgeAgent 负责
///   - 这样设计使得从模拟器切换到真实硬件 DAQ 时，只需替换数据源，无需修改质量逻辑
///
/// MQTT 主题：molding/{MachineId}/cycle/raw
/// QoS：AtLeastOnce (1)，确保每条周期数据至少送达一次
/// </summary>
public class RawCycleMessage
{
    /// <summary>消息唯一标识符，用于防止重复处理（自动生成 GUID）</summary>
    public string MessageId { get; set; } = Guid.NewGuid().ToString();

    /// <summary>注塑机编号，例如 "IMM-01"，用于区分不同设备</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>周期唯一 ID，通常为 Unix 时间戳（毫秒），全局唯一</summary>
    public long CycleId { get; set; }

    /// <summary>当班周期序号，从 1 开始递增，每班清零</summary>
    public int CycleNumber { get; set; }

    /// <summary>周期开始时间（含时区信息）</summary>
    public DateTimeOffset CycleStartTime { get; set; }

    /// <summary>周期结束时间（含时区信息）</summary>
    public DateTimeOffset CycleEndTime { get; set; }

    /// <summary>本次周期总时长（秒），等于合模 + 注射 + 保压 + 冷却 + 开模的总和</summary>
    public double CycleTimeSeconds { get; set; }

    /// <summary>当前使用的模具编号，例如 "MOLD-A001"</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>当班班次编号，例如 "Day"、"Night"、"Evening"</summary>
    public string ShiftId { get; set; } = string.Empty;

    // ── 机器工艺参数（扁平化存储，方便 MQTT 传输）──────────────────────────────

    /// <summary>注射峰值压力（Bar）：熔料充填型腔时的最高压力</summary>
    public double InjectionPressureBar { get; set; }

    /// <summary>注射速度（mm/s）：螺杆前进推料的线速度</summary>
    public double InjectionSpeedMmS { get; set; }

    /// <summary>保压压力（Bar）：充填完成后维持的压力，补偿冷却收缩</summary>
    public double PackingPressureBar { get; set; }

    /// <summary>保压时间（秒）：保压阶段持续时长</summary>
    public double PackingTimeS { get; set; }

    /// <summary>冷却时间（秒）：保压结束到开模前的冷却等待时间</summary>
    public double CoolingTimeS { get; set; }

    /// <summary>缓冲垫量（mm）：注射完成后螺杆前端残留的料垫厚度，反映计量精度</summary>
    public double CushionMm { get; set; }

    /// <summary>喷嘴温度（℃）：熔料进入型腔前的最终温度</summary>
    public double NozzleTempDegC { get; set; }

    /// <summary>固定侧模温（℃）：定模一侧冷却水道维持的模具温度</summary>
    public double MoldTempFixedDegC { get; set; }

    /// <summary>移动侧模温（℃）：动模一侧冷却水道维持的模具温度</summary>
    public double MoldTempMovingDegC { get; set; }

    /// <summary>实际注射重量（克）：每次注射的物料重量，反映计量稳定性</summary>
    public double ShotWeightG { get; set; }

    // ── 型腔压力特征（已提取的特征值，不传原始曲线以节省 MQTT 带宽）──────────

    /// <summary>
    /// 各型腔各传感器的压力特征列表。
    /// 多型腔模具每个型腔可以有多个传感器（近浇口、远浇口等），
    /// 因此列表中可能包含 CavityCount × SensorsPerCavity 条记录。
    /// 例如：4 腔模具每腔 2 个传感器 = 8 条记录。
    /// </summary>
    public List<CavityFeaturesMessage> CavityFeatures { get; set; } = new();

    /// <summary>消息发布时间（UTC），用于时序对齐和延迟监控</summary>
    public DateTimeOffset PublishedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>标记数据来源是否为模拟器（true=模拟数据，false=真实硬件采集）</summary>
    public bool IsSimulated { get; set; } = true;
}
