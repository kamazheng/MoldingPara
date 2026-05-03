namespace MoldingPara.Domain.Entities.Cycle;

/// <summary>
/// 腔内压力原始曲线数据。
/// 存储一个注塑周期中，某个型腔内压力传感器采集到的完整时序数据。
/// 采样频率通常为1000Hz（每毫秒一个点），一条曲线约含数百至数千个采样点。
/// </summary>
public class CavityPressureCurve
{
    /// <summary>时间戳数组，单位：毫秒(ms)，相对于本周期开始时刻的偏移量。</summary>
    public float[] TimestampsMs { get; set; } = Array.Empty<float>();

    /// <summary>对应每个时间戳的腔内压力值数组，单位：Bar（巴）。</summary>
    public float[] PressureBar { get; set; } = Array.Empty<float>();

    /// <summary>有效采样点数量，应等于 TimestampsMs 和 PressureBar 数组的长度。</summary>
    public int SampleCount { get; set; }

    /// <summary>采样频率，单位：Hz（赫兹）。默认1000Hz，即每毫秒采一个点。</summary>
    public float SamplingRateHz { get; set; } = 1000f;

    /// <summary>曲线采集完成的时间戳（UTC），用于与周期记录对齐和追溯。</summary>
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// 从腔内压力曲线中提取的特征量集合。
/// 这些特征量是SPC监控和质量判定的核心输入：
/// 每个特征量都对应一种物理现象，工程师通过监控这些特征量来判断注塑工艺是否稳定。
/// </summary>
public class CavityPressureFeatures
{
    /// <summary>峰值压力，单位：Bar。反映充填/切换阶段型腔内最高压力，与零件密度密切相关。</summary>
    public double PeakPressureBar { get; set; }

    /// <summary>到达峰值压力的时间，单位：ms（毫秒）。反映充填速率，过长说明填充阻力大。</summary>
    public double TimeToPeakMs { get; set; }

    /// <summary>切换点时刻的腔内压力，单位：Bar。切换点是从速度控制切换到压力控制的时刻。</summary>
    public double PressureAtSwitchoverBar { get; set; }

    /// <summary>
    /// 曲线下面积（积分），单位：Bar·ms。
    /// 反映型腔受到的总压力"冲量"，与零件最终重量和尺寸高度相关。
    /// 是RJG eDart等系统中最重要的质量相关参数之一。
    /// </summary>
    public double AreaUnderCurveBarMs { get; set; }

    /// <summary>填充时间：从熔料进入型腔（压力>5Bar）到达峰值压力的时间，单位：ms。</summary>
    public double FillTimeMs { get; set; }

    /// <summary>浇口冻封时间：浇口处塑料完全凝固、不再有补料的时刻，单位：ms。超过此时间再延长保压无效。</summary>
    public double GateFreezingTimeMs { get; set; }

    /// <summary>浇口冻封时刻的腔内压力，单位：Bar。该值影响零件的最终密度和收缩率。</summary>
    public double PressureAtGateFreezeBar { get; set; }

    /// <summary>压力上升速率，单位：Bar/ms。反映注射速度，过高可能导致飞边，过低可能导致短射。</summary>
    public double PressureRiseRateBarPerMs { get; set; }

    /// <summary>峰值后最大压力下降速率，单位：Bar/ms。反映保压切换的响应速度和冷却效率。</summary>
    public double MaxPressureDropRateBarPerMs { get; set; }

    /// <summary>保压结束时的腔内压力，单位：Bar。该值越低说明保压段压力耗散越完全，零件残余应力越小。</summary>
    public double PackingEndPressureBar { get; set; }
}

/// <summary>
/// 单个型腔的完整压力记录，将原始曲线和提取的特征量打包在一起。
/// 一个注塑周期（InjectionCycle）包含多个此记录，每个型腔对应一条。
/// </summary>
public class CavityPressureRecord
{
    /// <summary>型腔编号，从1开始计数（1号腔、2号腔...），与模具设计图对应。</summary>
    public int CavityNumber { get; set; }

    /// <summary>压力传感器的唯一标识符，用于校准和传感器管理（对应CavitySpec.SensorId）。</summary>
    public string SensorId { get; set; } = string.Empty;

    /// <summary>该型腔本周期采集到的原始压力曲线（含时间戳和压力值数组）。</summary>
    public CavityPressureCurve Curve { get; set; } = new();

    /// <summary>从原始曲线中提取的特征量（峰值、面积、填充时间等），用于SPC和质量判定。</summary>
    public CavityPressureFeatures Features { get; set; } = new();
}
