namespace MoldingPara.Shared.DTOs;

/// <summary>
/// SPC 控制图数据传输对象，包含完整的控制图展示所需数据。
/// 前端 SPC 看板用此对象渲染 Xbar 控制图（均值图），显示过程稳定性。
/// 包括：控制限/规格限、能力指数（Cp/Cpk/Ppk）、历史数据点和报警点。
/// </summary>
public class ControlChartDto
{
    /// <summary>此控制图对应的注塑机编号</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>被监控的参数名称，例如 "InjectionPressure"、"Cavity1PeakPressure"</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>
    /// 统计控制上限 UCL（Upper Control Limit）（与参数单位相同）。
    /// UCL = 均值 + 3σ，超出此线判定为过程失控（SPC Rule 1）。
    /// </summary>
    public double Ucl { get; set; }

    /// <summary>
    /// 统计控制下限 LCL（Lower Control Limit）（与参数单位相同）。
    /// LCL = 均值 - 3σ，低于此线同样判定为过程失控。
    /// </summary>
    public double Lcl { get; set; }

    /// <summary>控制图中心线，即参数的统计均值（过去 N 个数据点的平均值）</summary>
    public double CenterLine { get; set; }

    /// <summary>
    /// 规格上限 USL（Upper Specification Limit）（与参数单位相同）。
    /// 由产品工程规格定义，超过此值产品判废。与 UCL 不同，UCL 来自统计计算。
    /// </summary>
    public double Usl { get; set; }

    /// <summary>
    /// 规格下限 LSL（Lower Specification Limit）（与参数单位相同）。
    /// 由产品工程规格定义，低于此值产品判废。
    /// </summary>
    public double Lsl { get; set; }

    /// <summary>
    /// 过程能力指数 Cp（无单位）：Cp = (USL - LSL) / (6σ)。
    /// 衡量过程分布宽度与规格宽度的比值，仅考虑散布不考虑偏移。
    /// Cp ≥ 1.33 为优秀，1.0～1.33 为合格，＜ 1.0 为不足。
    /// </summary>
    public double Cp { get; set; }

    /// <summary>
    /// 过程能力指数 Cpk（无单位）：考虑均值偏移的修正 Cp。
    /// Cpk = min((USL - μ), (μ - LSL)) / (3σ)，越大越好，≥ 1.33 为优秀。
    /// </summary>
    public double Cpk { get; set; }

    /// <summary>
    /// 过程性能指数 Ppk（无单位）：使用总体标准差计算的长期能力指数。
    /// 与 Cpk 类似，但包含了长期漂移和系统性变差，通常 Ppk ≤ Cpk。
    /// </summary>
    public double Ppk { get; set; }

    /// <summary>用于计算本控制图的样本数量（数据点数）</summary>
    public int SampleCount { get; set; }

    /// <summary>控制图的历史数据点列表，按时间顺序排列，用于折线图渲染</summary>
    public List<ChartPointDto> DataPoints { get; set; } = new();

    /// <summary>在此时间段内触发的 SPC 报警列表，用于在控制图上标注报警点</summary>
    public List<SpcAlarmDto> Alarms { get; set; } = new();

    /// <summary>控制图计算完成的时间（UTC），用于前端显示"数据截至时间"</summary>
    public DateTimeOffset CalculatedAt { get; set; }
}

/// <summary>
/// 控制图上单个数据点，对应某一注射周期的参数测量值。
/// 前端用此绘制折线图中的每个数据点，违规点用特殊颜色标注。
/// </summary>
public class ChartPointDto
{
    /// <summary>对应的注射周期 ID，可用于下钻查看该周期的详情</summary>
    public long CycleId { get; set; }

    /// <summary>该数据点的采集时间（UTC）</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>参数的实际测量值（单位与控制图一致）</summary>
    public double Value { get; set; }

    /// <summary>该数据点是否为 SPC 违规点（true=违规，前端用红色标注）</summary>
    public bool IsViolation { get; set; }

    /// <summary>如果是违规点，记录触发的 SPC 规则编号（1～4）；正常点为 0</summary>
    public int ViolationRule { get; set; }
}
