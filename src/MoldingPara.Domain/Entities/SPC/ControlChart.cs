using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.SPC;

/// <summary>
/// SPC控制图实体。
/// 存储对一组注塑工艺参数历史数据进行统计分析后得到的完整控制图信息，
/// 包括控制限（UCL/LCL）、规格限（USL/LSL）、过程能力指数和判异报警列表。
/// 由 ISpcCalculator.Calculate() 方法生成，展示在桌面HMI的示波器/SPC看板页面。
/// </summary>
public class ControlChart
{
    /// <summary>控制图唯一标识符，格式通常为"{MachineId}-{ParameterName}"，如"M001-PeakPressureBar"。</summary>
    public string ChartId { get; set; } = string.Empty;

    /// <summary>机器ID，标识此控制图监控的是哪台注塑机的参数。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>被监控的参数名称，如"PeakPressureBar"（峰值压力）、"FillTimeMs"（填充时间）。</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>型腔上下文，如"Cavity1"（仅监控1号腔）或空字符串（监控全腔平均）。</summary>
    public string CavityContext { get; set; } = string.Empty;

    /// <summary>控制图类型，决定图形的绘制方式和控制限计算方法（ImR、X-bar等）。</summary>
    public ControlChartType ChartType { get; set; }

    /// <summary>统计控制上限（Upper Control Limit），= 均值 + 3σ_within。超出此线触发规则1报警。</summary>
    public double Ucl { get; set; }

    /// <summary>统计控制下限（Lower Control Limit），= 均值 - 3σ_within。低于此线触发规则1报警。</summary>
    public double Lcl { get; set; }

    /// <summary>控制图中心线（与均值相同），是判断数据点偏向哪侧的参考基准。</summary>
    public double CenterLine { get; set; }

    /// <summary>规格上限（Upper Specification Limit），由工程师或客户设定，与UCL无关。超出USL产品为废品。</summary>
    public double Usl { get; set; }

    /// <summary>规格下限（Lower Specification Limit），低于LSL产品为废品。</summary>
    public double Lsl { get; set; }

    /// <summary>当前数据集的过程均值，也是控制图的中心线值。</summary>
    public double Mean { get; set; }

    /// <summary>总体样本标准差（用于Pp/Ppk计算，反映长期过程变异）。</summary>
    public double StdDev { get; set; }

    /// <summary>过程能力指数Cp，仅考虑过程宽度与规格宽度之比，不考虑均值偏移。≥1.33为基本合格。</summary>
    public double Cp { get; set; }

    /// <summary>过程能力指数Cpk，同时考虑过程宽度和均值偏移。是最常用的综合能力指标。≥1.33为合格。</summary>
    public double Cpk { get; set; }

    /// <summary>过程性能指数Ppk，基于总体σ的Cpk（长期能力）。与Cpk差距大说明存在特殊原因变异。</summary>
    public double Ppk { get; set; }

    /// <summary>参与此次计算的数据点总数（样本量）。</summary>
    public int SampleCount { get; set; }

    /// <summary>控制图上的所有数据点列表（含个体值、移动极差和是否违规标记）。</summary>
    public List<ControlChartPoint> DataPoints { get; set; } = new();

    /// <summary>此控制图检测到的所有SPC判异报警列表。过程受控时为空列表。</summary>
    public List<SpcAlarm> Alarms { get; set; } = new();

    /// <summary>控制图计算完成的时间戳（UTC），用于判断数据是否过期。</summary>
    public DateTimeOffset CalculatedAt { get; set; } = DateTimeOffset.UtcNow;
}
