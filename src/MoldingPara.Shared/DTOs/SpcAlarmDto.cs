namespace MoldingPara.Shared.DTOs;

/// <summary>
/// SPC（统计过程控制）报警数据传输对象。
/// 当边缘代理或服务器的 SPC 引擎检测到过程失控（违反 Western Electric 控制规则）时，
/// 生成此报警并通过 SignalR 推送到前端 SPC 看板。
/// 与质量决策不同：SPC 报警关注的是过程趋势异常，不一定当前产品是废品。
/// </summary>
public class SpcAlarmDto
{
    /// <summary>报警记录的数据库主键 ID（服务器持久化时使用）</summary>
    public long Id { get; set; }

    /// <summary>触发此 SPC 报警的注塑机编号</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>
    /// 发生失控的参数名称，例如：
    /// "InjectionPressure"（注射压力）、"Cushion"（缓冲垫量）、"Cavity1PeakPressure"（1号腔峰值压力）
    /// </summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>
    /// 触发的 SPC 规则编号（基于 Nelson/Western Electric 规则）：
    /// 1 = 超出 ±3σ 控制限（最严重，明显失控）
    /// 2 = 连续 9 点在均值同侧（过程漂移）
    /// 3 = 连续 6 点单调递增或递减（趋势性变化）
    /// 4 = 连续 14 点交替升降（锯齿振荡）
    /// </summary>
    public int Rule { get; set; }

    /// <summary>人类可读的报警描述，说明哪个规则被触发及当时的数值</summary>
    public string Description { get; set; } = string.Empty;

    /// <summary>SPC 引擎检测到此报警的时间（UTC）</summary>
    public DateTimeOffset DetectedAt { get; set; }

    /// <summary>是否已被操作员确认（acknowledged）。未确认的报警会在看板上持续高亮显示。</summary>
    public bool IsAcknowledged { get; set; }
}
