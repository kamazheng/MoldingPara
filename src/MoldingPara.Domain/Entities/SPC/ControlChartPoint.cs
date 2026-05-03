namespace MoldingPara.Domain.Entities.SPC;

/// <summary>
/// 控制图上的单个数据点。
/// 对应ImR图中的一个观测值（I图上的点），同时携带与前一点的移动极差（MR图上的点）。
/// HMI通过 IsViolation 标记在图表上用红色高亮显示违规点，并显示触发的规则编号。
/// </summary>
public class ControlChartPoint
{
    /// <summary>关联的注塑周期ID（对应 InjectionCycle.CycleId），实现从控制图到生产数据的正向追溯。</summary>
    public long CycleId { get; set; }

    /// <summary>该数据点的采集时间戳（UTC），用于控制图的时间轴显示。</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>该点的参数测量值（如峰值压力885.2 Bar），在I图（个体值图）上绘制的纵坐标。</summary>
    public double Value { get; set; }

    /// <summary>与前一点的移动极差（|当前值 - 前一值|），在MR图（移动极差图）上绘制的纵坐标。第一个点为0。</summary>
    public double MovingRange { get; set; }

    /// <summary>此点是否触发了任意SPC判异规则。true时HMI用特殊颜色（红色/橙色）标记此点。</summary>
    public bool IsViolation { get; set; }

    /// <summary>触发的规则编号（1~8），对应 SpcRuleViolation 枚举的整数值。未违规时为0。</summary>
    public int ViolationRule { get; set; }
}
