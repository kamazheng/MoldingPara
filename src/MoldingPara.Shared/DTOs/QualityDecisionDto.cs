namespace MoldingPara.Shared.DTOs;

/// <summary>
/// 质量决策结果数据传输对象。
/// 封装边缘代理对单个注射周期的质量判定结论，包括判定结果、置信度和所有违规详情。
/// 通过 MQTT 上报给服务器，再经由 SignalR 推送到前端质量看板实时显示。
/// </summary>
public class QualityDecisionDto
{
    /// <summary>对应的注射周期 ID，与 CycleCompletedMessage.CycleId 一致</summary>
    public long CycleId { get; set; }

    /// <summary>做出此决策的注塑机编号</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>
    /// 最终质量判定结论：
    /// "Good"    = 合格品，正常入库
    /// "Suspect" = 可疑品，需人工复检
    /// "Scrap"   = 废品，直接分拣到废品仓
    /// </summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>
    /// 决策来源标识：
    /// "EdgeAgent"    = 边缘代理本地实时判定
    /// "CentralServer"= 中心服务器二次判定
    /// "ManualOverride"= 人工覆盖
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// 决策置信度（0.0～1.0）：
    /// 越接近 1.0 表示决策越确定，0.98 以上通常认为高置信度。
    /// 当存在违规项时，置信度会根据偏差幅度计算降低。
    /// </summary>
    public double ConfidenceScore { get; set; }

    /// <summary>做出质量决策的具体时间（UTC）</summary>
    public DateTimeOffset DecisionTime { get; set; }

    /// <summary>本次决策发现的所有参数违规详情列表（合格时为空列表）</summary>
    public List<ViolationDto> Violations { get; set; } = new();

    /// <summary>
    /// 分拣目标料仓编号：
    /// 1 = 合格品仓，2 = 废品仓，3 = 可疑品仓
    /// </summary>
    public int SortingBin { get; set; }
}

/// <summary>
/// 单条参数违规详情，描述哪个参数、如何超出了哪个限值。
/// 一次质量判定可能包含多条违规记录（例如同时注射压力高且充填时间长）。
/// </summary>
public class ViolationDto
{
    /// <summary>违规的参数名称，例如 "InjectionPressure"、"Cavity1PeakPressure"</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>
    /// 违规类型：
    /// "AboveUSL"  = 超过规格上限（直接判废）
    /// "BelowLSL"  = 低于规格下限（直接判废）
    /// "NearUSL"   = 接近规格上限（判可疑）
    /// "NearLSL"   = 接近规格下限（判可疑）
    /// "SensorFault"= 传感器异常（直接判废并停机）
    /// </summary>
    public string ViolationType { get; set; } = string.Empty;

    /// <summary>参数的实际测量值（单位与参数定义一致）</summary>
    public double ActualValue { get; set; }

    /// <summary>触发本次违规的限值（超过 USL 时为上限值，低于 LSL 时为下限值）</summary>
    public double LimitValue { get; set; }

    /// <summary>人类可读的违规描述，例如 "InjectionPressure AboveUSL: actual=165.2 Bar, limit=160.0/100.0"</summary>
    public string Description { get; set; } = string.Empty;
}
