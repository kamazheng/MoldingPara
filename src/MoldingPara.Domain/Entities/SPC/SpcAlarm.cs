using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.SPC;

/// <summary>
/// SPC判异报警实体。
/// 当控制图检测到威斯康辛电气8条规则中的任意一条被触发时，
/// 系统生成此报警记录并推送给HMI看板和操作员。
/// 报警需要由工程师确认（Acknowledge）后才会从活动报警列表中消除，
/// 保留历史记录供后续根本原因分析（Root Cause Analysis）使用。
/// </summary>
public class SpcAlarm
{
    /// <summary>报警记录唯一ID，持久化时自增生成。</summary>
    public long Id { get; set; }

    /// <summary>产生此报警的机器ID。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>触发报警的参数名称，如"PeakPressureBar"（峰值压力）。</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>触发的威斯康辛电气规则类型（规则1~8），决定报警的严重程度和建议处理方式。</summary>
    public SpcRuleViolation Rule { get; set; }

    /// <summary>报警描述文字，由算法自动生成，说明哪条规则在哪个点触发，如：
    /// "9 consecutive points same side of centerline ending at point 42"（连续9点在均值同侧）。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>报警检测时间（UTC），即统计算法发现违规的时刻。</summary>
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>此报警是否已被工程师确认（Acknowledged）。
    /// 未确认的报警在HMI中持续闪烁提示，直到操作员手动确认为止。</summary>
    public bool IsAcknowledged { get; set; }

    /// <summary>报警被确认的时间戳（UTC）。未确认时为null。</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }

    /// <summary>确认此报警的操作员工号，用于操作审计和绩效追踪。</summary>
    public string AcknowledgedBy { get; set; } = string.Empty;

    /// <summary>触发此报警的关键数据点列表（通常是最后一个违规点或整个违规窗口的点），
    /// HMI据此在控制图上高亮显示这些点，帮助工程师直观判断。</summary>
    public List<ControlChartPoint> TriggerPoints { get; set; } = new();
}
