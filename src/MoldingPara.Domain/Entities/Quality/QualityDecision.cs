using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.Quality;

/// <summary>
/// 质量判定决策实体。
/// 边缘代理（EdgeAgent）或中心服务器（Server）对一个注塑周期产出的零件所做的最终质量裁定。
/// 包含判定结果、判定依据（违规列表）、置信度和决策耗时等完整信息，支持全链路质量追溯。
/// 目标：边缘侧决策延迟 &lt;10ms，确保在下一模零件顶出前完成分拣指令下发。
/// </summary>
public class QualityDecision
{
    /// <summary>决策记录的唯一ID，持久化到数据库时自增生成。</summary>
    public long Id { get; set; }

    /// <summary>对应的注塑周期ID（关联 InjectionCycle.CycleId），实现质量决策与生产数据的一对一绑定。</summary>
    public long CycleId { get; set; }

    /// <summary>做出此决策的机器ID，方便按机器过滤和统计良品率。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>质量判定结果：合格(Good)、可疑(Suspect)、废品(Scrap)或返工(Rework)。</summary>
    public QualityResult Result { get; set; }

    /// <summary>决策来源：EdgeAgent（边缘自动）、Server（服务器覆盖）或 Manual（人工修改）。</summary>
    public DecisionSource Source { get; set; }

    /// <summary>触发此次判定的所有违规详情列表。合格品此列表为空；废品至少包含一条违规记录。</summary>
    public List<QualityViolation> Violations { get; set; } = new();

    /// <summary>算法置信度，范围 0.0~1.0。1.0 表示参数明确超限（硬判定）；
    /// 低于0.9通常意味着基于曲线相似度的软判定，建议人工复核。</summary>
    public double ConfidenceScore { get; set; } = 1.0;

    /// <summary>决策做出的时间戳（UTC），用于延迟统计和审计日志。</summary>
    public DateTimeOffset DecisionTime { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>决策执行者标识：自动判定时为服务名称（如"EdgeQualityEvaluator"），人工修改时为操作员工号。</summary>
    public string DecidedBy { get; set; } = string.Empty;

    /// <summary>补充说明文字，人工复核时操作员填写原因（如"目视检验合格，升级为Good"）。</summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>决策耗时，单位：ms（毫秒）。从收到周期数据到决策完成的端到端延迟。
    /// 目标值：边缘侧 &lt;10ms，确保在零件顶出前完成分拣指令。</summary>
    public double DecisionLatencyMs { get; set; }
}
