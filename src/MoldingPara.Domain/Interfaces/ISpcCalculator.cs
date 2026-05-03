using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Interfaces;

/// <summary>
/// SPC（统计过程控制）计算器接口。
/// 定义注塑过程参数的统计分析能力：控制图计算、威斯康辛电气判异规则检验、
/// 过程能力指数（Cp/Cpk/Pp/Ppk）计算，以及EWMA早期漂移检测。
/// 实现类为 SpcCalculator，注入到质量评估管线中。
/// </summary>
public interface ISpcCalculator
{
    /// <summary>
    /// 计算控制图（默认为个体-移动极差图 ImR）。
    /// 输入一组历史观测值，计算中心线(CL)、控制上限(UCL)、控制下限(LCL)，
    /// 并自动运行威斯康辛电气规则检验填充报警列表。
    /// </summary>
    /// <param name="machineId">机器ID，用于标识控制图归属。</param>
    /// <param name="parameterId">参数名称，如"PeakPressureBar"。</param>
    /// <param name="values">按时间顺序排列的观测值序列，至少需要2个点。</param>
    /// <param name="usl">规格上限（Upper Specification Limit）。</param>
    /// <param name="lsl">规格下限（Lower Specification Limit）。</param>
    /// <param name="chartType">控制图类型，默认为ImR（适合注塑逐模单点数据）。</param>
    /// <returns>包含控制限、过程能力指数和报警列表的完整控制图对象。</returns>
    ControlChart Calculate(string machineId, string parameterId, IReadOnlyList<double> values, double usl, double lsl, ControlChartType chartType = ControlChartType.ImR);

    /// <summary>
    /// 检验威斯康辛电气8条判异规则（Western Electric Rules）。
    /// 即使所有点都在±3σ以内（规则1未触发），其他7条规则也能识别过程漂移或不稳定的早期信号。
    /// </summary>
    /// <param name="machineId">机器ID。</param>
    /// <param name="parameterId">参数名称。</param>
    /// <param name="values">按时间顺序排列的观测值序列。</param>
    /// <param name="chart">已计算好的控制图（提供均值、标准差和控制限）。</param>
    /// <returns>所有违规的SPC报警列表；过程受控时返回空列表。</returns>
    List<SpcAlarm> CheckWesternElectricRules(string machineId, string parameterId, IReadOnlyList<double> values, ControlChart chart);

    /// <summary>
    /// 计算过程能力指数（Cp、Cpk、Pp、Ppk）。
    /// Cp/Cpk 基于组内标准差（短期能力），Pp/Ppk 基于总体标准差（长期性能）。
    /// Cpk ≥ 1.67 为优秀，≥ 1.33 为合格，≥ 1.0 为边缘，&lt; 1.0 为不合格。
    /// </summary>
    /// <param name="mean">过程均值。</param>
    /// <param name="stdDevWithin">组内标准差（由移动极差均值/d2 估算）。</param>
    /// <param name="stdDevOverall">总体标准差（样本标准差）。</param>
    /// <param name="usl">规格上限。</param>
    /// <param name="lsl">规格下限。</param>
    /// <param name="sampleCount">用于计算的样本数量。</param>
    /// <returns>包含 Cp、Cpk、Pp、Ppk 和能力分级的过程能力对象。</returns>
    ProcessCapability ComputeCapability(double mean, double stdDevWithin, double stdDevOverall, double usl, double lsl, int sampleCount);

    /// <summary>
    /// 计算EWMA（指数加权移动平均）控制图，专门用于早期漂移检测。
    /// Lambda（λ）=0.2 是检测0.5~1.5σ小偏移的标准推荐值；
    /// L=3.0 对应渐近EWMA控制限，误报率与±3σ ImR图相当。
    /// 注意：控制限基于组内σ（由移动极差估算），而非总体σ，
    /// 这样可以避免过程偏移本身膨胀σ导致漂移被掩盖。
    /// </summary>
    /// <param name="values">按时间顺序排列的观测值序列，至少需要2个点。</param>
    /// <param name="lambda">EWMA平滑系数，范围0~1，默认0.2（对小漂移敏感）。越小对历史权重越大。</param>
    /// <param name="L">控制限宽度系数，默认3.0（对应约99.7%置信区间）。</param>
    /// <returns>EWMA值数组、EWMA控制上限(EwmaUcl)、EWMA控制下限(EwmaLcl)。</returns>
    (double[] EwmaValues, double EwmaUcl, double EwmaLcl) ComputeEwma(
        IReadOnlyList<double> values, double lambda = 0.2, double L = 3.0);
}
