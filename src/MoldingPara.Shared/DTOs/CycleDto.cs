namespace MoldingPara.Shared.DTOs;

/// <summary>
/// 单次注射周期数据传输对象，包含完整的工艺参数和质量判定结果。
/// 用于服务器 API 返回历史周期数据，以及 SignalR 实时推送最新周期信息到前端看板。
/// 与 CycleCompletedMessage 不同：CycleDto 是已经过服务器处理和存储后的"干净"数据结构。
/// </summary>
public class CycleDto
{
    /// <summary>周期唯一 ID（Unix 时间戳毫秒），全局唯一，可用于下钻查询</summary>
    public long CycleId { get; set; }

    /// <summary>所属注塑机编号，例如 "IMM-01"</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>生产此周期时使用的模具编号</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>当班周期序号，从 1 开始，每班清零</summary>
    public int CycleNumber { get; set; }

    /// <summary>本次周期的开始时间（含时区）</summary>
    public DateTimeOffset CycleStartTime { get; set; }

    /// <summary>完整周期时间（秒），含注射+保压+冷却+开合模</summary>
    public double CycleTimeSeconds { get; set; }

    // ── 工艺参数（与 CycleCompletedMessage 字段含义相同）────────────────────────

    /// <summary>注射峰值压力（Bar）</summary>
    public double InjectionPressureBar { get; set; }

    /// <summary>注射速度（mm/s）</summary>
    public double InjectionSpeedMmS { get; set; }

    /// <summary>保压压力（Bar）</summary>
    public double PackingPressureBar { get; set; }

    /// <summary>保压时间（秒）</summary>
    public double PackingTimeS { get; set; }

    /// <summary>冷却时间（秒）</summary>
    public double CoolingTimeS { get; set; }

    /// <summary>缓冲垫量（mm），反映计量精度</summary>
    public double CushionMm { get; set; }

    /// <summary>喷嘴温度（℃）</summary>
    public double NozzleTempDegC { get; set; }

    /// <summary>固定侧模温（℃）</summary>
    public double MoldTempFixedDegC { get; set; }

    /// <summary>移动侧模温（℃）</summary>
    public double MoldTempMovingDegC { get; set; }

    /// <summary>实际注射重量（克）</summary>
    public double ShotWeightG { get; set; }

    // ── 质量判定结果 ─────────────────────────────────────────────────────────────

    /// <summary>质量判定结果："Good"、"Suspect" 或 "Scrap"</summary>
    public string QualityResult { get; set; } = string.Empty;

    /// <summary>分拣料仓编号：1=合格品仓，2=废品仓，3=可疑品仓</summary>
    public int SortingBin { get; set; }

    /// <summary>违规项描述列表，合格时为空；废品/可疑时包含超限原因</summary>
    public List<string> Violations { get; set; } = new();

    /// <summary>各型腔压力特征列表，多型腔模具每个型腔对应一条</summary>
    public List<CavityFeatureDto> CavityFeatures { get; set; } = new();
}

/// <summary>
/// 单个型腔的压力曲线特征值 DTO，与 CavityFeaturesMessage 对应。
/// 从原始压力曲线中提取的关键数值，用于质量评估和历史趋势分析。
/// </summary>
public class CavityFeatureDto
{
    /// <summary>型腔编号，从 1 开始</summary>
    public int CavityNumber { get; set; }

    /// <summary>型腔峰值压力（Bar）：充填阶段中型腔内的最高压力</summary>
    public double PeakPressureBar { get; set; }

    /// <summary>达到峰值压力的时间（毫秒）：从注射开始计时</summary>
    public double TimeToPeakMs { get; set; }

    /// <summary>压力曲线面积（Bar·ms）：整条压力-时间曲线下的积分值，代表充填总能量</summary>
    public double AreaUnderCurveBarMs { get; set; }

    /// <summary>充填时间（毫秒）：从注射开始到型腔充满的时长</summary>
    public double FillTimeMs { get; set; }

    /// <summary>浇口凝固时间（毫秒）：保压完成、浇口冻结封口所需时间</summary>
    public double GateFreezingTimeMs { get; set; }

    /// <summary>充填阶段压力-时间积分（Bar·ms）</summary>
    public double FillPhaseAucBarMs { get; set; }

    /// <summary>保压阶段压力-时间积分（Bar·ms）</summary>
    public double PackingPhaseAucBarMs { get; set; }
}
