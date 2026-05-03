namespace MoldingPara.Domain.Entities;

/// <summary>
/// 系统报警记录实体。
/// 记录注塑生产过程中产生的各类报警事件，包括工艺异常、机器故障、SPC统计报警和质量判定报警。
/// 报警记录持久化到数据库，支持按时间、机器、类型和严重程度进行筛选和统计分析。
/// 与 SpcAlarm 的区别：SpcAlarm 专门针对SPC统计规则违反，
/// 而 AlarmRecord 是更通用的全系统事件日志。
/// </summary>
public class AlarmRecord
{
    /// <summary>报警记录唯一ID（数据库自增主键）。</summary>
    public long Id { get; set; }

    /// <summary>产生报警的机器ID（对应 InjectionMachine.MachineId）。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>报警代码，系统内部定义的标准化代码（如"PROC-001"表示工艺超限），
    /// 用于自动化处理和报表统计（按代码频次分析常见问题）。</summary>
    public string AlarmCode { get; set; } = string.Empty;

    /// <summary>报警类型分类（枚举字符串）：
    ///   "Process" — 工艺参数超出规格限；
    ///   "Machine" — 机器硬件故障（传感器、气缸等）；
    ///   "SPC"     — SPC统计判异规则触发；
    ///   "Quality" — 质量评估结果异常（废品率过高等）。</summary>
    public string AlarmType { get; set; } = string.Empty; // "Process", "Machine", "SPC", "Quality"

    /// <summary>报警严重程度：
    ///   "Critical" — 严重，需立即停机处理；
    ///   "Warning"  — 警告，需关注但可继续生产；
    ///   "Info"     — 信息提示，记录备查。</summary>
    public string Severity { get; set; } = string.Empty; // "Critical", "Warning", "Info"

    /// <summary>报警详细描述文字，人类可读，包含具体的触发原因和测量值，如
    /// "Cavity1 PeakPressure 950 Bar exceeded USL 900 Bar"。</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>报警触发时间（UTC），即系统检测到异常的时刻。</summary>
    public DateTimeOffset TriggeredAt { get; set; }

    /// <summary>报警消除时间（UTC），即异常恢复正常的时刻。未消除时为null（报警仍活跃）。</summary>
    public DateTimeOffset? ClearedAt { get; set; }

    /// <summary>报警是否仍处于活跃状态。true=报警未消除（异常仍在持续）；false=已恢复正常。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>报警是否已被操作员确认（Acknowledged）。
    /// 确认表示"知悉此报警，正在处理"，但不意味着问题已解决。</summary>
    public bool IsAcknowledged { get; set; }

    /// <summary>确认此报警的操作员工号。用于明确责任和绩效追踪。</summary>
    public string AcknowledgedBy { get; set; } = string.Empty;

    /// <summary>报警的扩展属性字典，存储特定报警类型的附加数据（键值对），如：
    ///   { "ActualValue": "950.2", "LimitValue": "900.0", "CycleId": "12345" }。</summary>
    public Dictionary<string, string> Details { get; set; } = new();
}
