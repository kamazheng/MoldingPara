namespace MoldingPara.Shared.Messages;

/// <summary>
/// 【已废弃】旧版周期完成消息，包含质量判定信息。
/// 新架构中模拟器只发布 RawCycleMessage（原始数据），EdgeAgent 负责质量判定。
/// 保留此类仅为向后兼容和反序列化旧消息，新代码请使用 RawCycleMessage。
/// </summary>
[Obsolete("使用 RawCycleMessage 替代。模拟器不再发布质量判定结果。")]
public class CycleCompletedMessage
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

    /// <summary>当班班次编号，例如 "SHIFT-A"，用于产量统计</summary>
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

    /// <summary>各型腔压力特征列表，多型腔模具每个型腔对应一条记录</summary>
    public List<CavityFeaturesMessage> CavityFeatures { get; set; } = new();

    // ── 质量判定结果 ─────────────────────────────────────────────────────────────

    /// <summary>质量判定结果：Good（合格）、Suspect（可疑）、Scrap（废品）</summary>
    public string QualityResult { get; set; } = "Good";

    /// <summary>分拣料仓编号：1=合格品仓，2=废品仓，3=可疑品仓</summary>
    public int SortingBin { get; set; } = 1;

    /// <summary>违规项列表，记录触发质量问题的具体参数名称及原因</summary>
    public List<string> Violations { get; set; } = new();

    /// <summary>消息发布时间（UTC），用于时序对齐和延迟监控</summary>
    public DateTimeOffset PublishedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// 单个型腔单个传感器的压力曲线特征值。
/// 将原始压力-时间曲线压缩为几个关键特征数字，大幅减少 MQTT 传输量。
/// 这些特征值可直接用于质量判定（无需传输完整曲线）。
///
/// 多传感器支持：每个型腔可安装多个压力传感器（如近浇口、远浇口），
/// 通过 SensorPosition 字段区分传感器位置。
/// </summary>
public class CavityFeaturesMessage
{
    /// <summary>型腔编号，从 1 开始；多型腔模具有多个编号</summary>
    public int CavityNumber { get; set; }

    /// <summary>
    /// 传感器位置标识，描述该传感器在型腔中的安装位置。
    /// 常见位置：
    ///   "NearGate"  — 近浇口（靠近注入口，压力最先到达且最高）
    ///   "FarGate"   — 远浇口（远离注入口，压力最后到达且较低）
    ///   "Center"    — 型腔中部（流动末端之前的中间区域）
    ///   "Runner"    — 流道中（主流道或分流道内的压力传感器）
    /// 默认 "NearGate" 表示唯一或最靠近浇口的传感器。
    /// </summary>
    public string SensorPosition { get; set; } = "NearGate";

    /// <summary>
    /// 传感器在型腔内的序号（从 1 开始），用于区分同一型腔内的多个传感器。
    /// 例如：型腔 1 近浇口传感器 = SensorIndex 1，远浇口传感器 = SensorIndex 2。
    /// </summary>
    public int SensorIndex { get; set; } = 1;

    /// <summary>型腔峰值压力（Bar）：充填阶段中型腔内测得的最高压力</summary>
    public double PeakPressureBar { get; set; }

    /// <summary>达到峰值压力的时间（毫秒）：从注射开始到峰值压力出现的时长，反映充填速度</summary>
    public double TimeToPeakMs { get; set; }

    /// <summary>压力曲线面积（Bar·ms）：整条压力-时间曲线下方的积分面积，综合反映充填能量</summary>
    public double AreaUnderCurveBarMs { get; set; }

    /// <summary>充填时间（毫秒）：从注射开始到型腔压力开始爬升（充填完成）的时长</summary>
    public double FillTimeMs { get; set; }

    /// <summary>浇口凝固时间（毫秒）：保压结束、浇口处熔料凝固封口所需时间</summary>
    public double GateFreezingTimeMs { get; set; }

    /// <summary>充填阶段曲线面积（Bar·ms）：仅计算充填段的压力-时间积分</summary>
    public double FillPhaseAucBarMs { get; set; }

    /// <summary>保压阶段曲线面积（Bar·ms）：仅计算保压段的压力-时间积分</summary>
    public double PackingPhaseAucBarMs { get; set; }
}
