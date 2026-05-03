using MoldingPara.Domain.Entities;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.Quality;

namespace MoldingPara.Domain.Interfaces;

/// <summary>
/// 质量评估器接口。
/// 定义对一个完整注塑周期进行质量判定的核心能力。
/// 实现类综合使用压力曲线分析（ICavityPressureAnalyzer）和SPC计算（ISpcCalculator），
/// 对照工艺监控配置（ProcessMonitoringConfig）中的规格限和控制限，
/// 输出最终的质量决策（QualityDecision）。
/// 边缘代理（EdgeAgent）在每个周期数据到达后调用此接口完成实时质量判定，目标延迟 &lt;10ms。
/// </summary>
public interface IQualityEvaluator
{
    /// <summary>
    /// 对指定注塑周期进行质量综合评估，返回最终质量决策。
    /// 评估步骤通常包括：
    /// 1. 检查各工艺参数是否超出规格限（USL/LSL）；
    /// 2. 对腔内压力曲线特征量进行SPC规则检验；
    /// 3. 对当前压力曲线与参考曲线进行余弦相似度比较；
    /// 4. 综合所有违规项给出 QualityResult（合格/可疑/废品）。
    /// </summary>
    /// <param name="cycle">包含完整工艺参数、压力曲线和阶段时序的注塑周期对象。</param>
    /// <param name="config">当前生效的过程监控配置（含参数限制、曲线偏差容差和报警开关）。</param>
    /// <returns>质量决策对象，包含判定结果、违规详情、置信度和决策耗时。</returns>
    QualityDecision Evaluate(InjectionCycle cycle, ProcessMonitoringConfig config);
}
