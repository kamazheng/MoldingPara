namespace MoldingPara.Domain.Entities.SPC;

/// <summary>
/// 过程能力分析结果实体。
/// 存储对某台机器某个工艺参数进行统计能力分析后的完整结果，
/// 包含短期能力指数（Cp/Cpk）和长期性能指数（Pp/Ppk）。
/// 这是IATF 16949、AIAG SPC手册要求的标准测量指标，
/// 用于评估注塑工艺是否有能力持续生产出满足客户规格的零件。
/// </summary>
public class ProcessCapability
{
    /// <summary>机器ID，标识此能力分析属于哪台注塑机。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>参数名称，如"PeakPressureBar"或"FillTimeMs"。</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>
    /// 过程能力指数Cp（Capability of Process）。
    /// 计算公式：Cp = (USL - LSL) / (6 × σ_within)。
    /// 只反映过程的散布宽度与规格宽度之比，不考虑均值是否居中。
    /// Cp=1.33是汽车行业的普遍最低要求。
    /// </summary>
    public double Cp { get; set; }

    /// <summary>
    /// 过程能力指数Cpk（Capability of Process considering off-center）。
    /// 计算公式：Cpk = Min[(USL-μ)/(3σ_within), (μ-LSL)/(3σ_within)]。
    /// 同时考虑过程宽度和均值偏移，是最常用的综合能力指标。
    /// Cpk &lt; Cp 说明均值偏离规格中心。目标：Cpk ≥ 1.33（汽车行业标准）。
    /// </summary>
    public double Cpk { get; set; }

    /// <summary>
    /// 过程性能指数Ppk（Performance capability with overall sigma）。
    /// 与Cpk相同公式，但使用总体σ（样本标准差，包含长期所有变异源）。
    /// Cp/Cpk vs Pp/Ppk差距大说明存在特殊原因变异（如班次差异、批次差异），
    /// 需要消除这些系统性原因才能将长期性能提升到短期能力水平。
    /// </summary>
    public double Ppk { get; set; }

    /// <summary>
    /// 过程性能指数Pp（Performance capability, spread only）。
    /// 公式：Pp = (USL - LSL) / (6 × σ_overall)。
    /// 长期版本的Cp，反映过程的长期散布与规格宽度之比。
    /// </summary>
    public double Pp { get; set; }

    /// <summary>过程均值μ，计算Cpk/Ppk时使用的中心位置估计。</summary>
    public double Mean { get; set; }

    /// <summary>组内短期标准差σ_within，由移动极差均值/d2估算，反映过程的固有随机变异。</summary>
    public double StdDevWithin { get; set; }

    /// <summary>总体长期标准差σ_overall（样本标准差），包含特殊原因变异，用于Pp/Ppk计算。</summary>
    public double StdDevOverall { get; set; }

    /// <summary>规格上限（Upper Specification Limit）。</summary>
    public double Usl { get; set; }

    /// <summary>规格下限（Lower Specification Limit）。</summary>
    public double Lsl { get; set; }

    /// <summary>参与此次能力分析的样本总数。建议至少125个点才能获得统计上可靠的能力估计。</summary>
    public int SampleCount { get; set; }

    /// <summary>
    /// 能力等级文字标签（供HMI看板用颜色编码显示）：
    ///   "Excellent"（Cpk ≥ 1.67，六西格玛水平，绿色）；
    ///   "Capable"（1.33 ≤ Cpk &lt; 1.67，满足汽车行业要求，浅绿）；
    ///   "Marginal"（1.00 ≤ Cpk &lt; 1.33，边缘，黄色，需改进）；
    ///   "Incapable"（Cpk &lt; 1.00，不合格，红色，必须立即改善工艺）。
    /// </summary>
    public string CapabilityClass { get; set; } = string.Empty;

    /// <summary>能力分析计算完成的时间戳（UTC）。</summary>
    public DateTimeOffset CalculatedAt { get; set; }
}
