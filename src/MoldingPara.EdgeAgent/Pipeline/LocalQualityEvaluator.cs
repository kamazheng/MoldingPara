using MoldingPara.Domain.Entities;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.Quality;
using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Enums;
using MoldingPara.Domain.Interfaces;

namespace MoldingPara.EdgeAgent.Pipeline;

/// <summary>
/// 本地质量评估器，在边缘节点实时判定注射产品质量。
/// 核心逻辑：将本次周期的所有工艺参数和型腔压力特征值，
/// 逐一与预配置的规格上限（USL）和下限（LSL）进行比较，
/// 找出所有违规项，然后根据违规类型综合判定最终质量等级。
///
/// 设计目标：无数据库访问、无网络调用，执行时间 &lt; 10ms（本地内存运算）。
/// 失败安全：零压力传感器读数（传感器断线）触发最高级别报警并要求停机。
/// </summary>
public class LocalQualityEvaluator : IQualityEvaluator
{
    private readonly ILogger<LocalQualityEvaluator> _logger;

    /// <summary>
    /// 构造函数，注入日志记录器。
    /// </summary>
    public LocalQualityEvaluator(ILogger<LocalQualityEvaluator> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 对单个注射周期进行全面质量评估，返回质量决策结果。
    /// 执行步骤：检查机器参数限值 → 检查型腔压力限值 → 综合判定结果 → 计算置信度。
    /// </summary>
    /// <param name="cycle">待评估的注射周期数据（含工艺参数和型腔压力特征）</param>
    /// <param name="config">此机器的监控配置（含所有参数的规格限值）</param>
    /// <returns>质量决策，含判定结果、所有违规项、置信度和决策耗时</returns>
    public QualityDecision Evaluate(InjectionCycle cycle, ProcessMonitoringConfig config)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var violations = new List<QualityViolation>(); // 收集所有违规项

        // ── 第一步：检查机器工艺参数是否在规格限值范围内 ───────────────────────
        CheckParameterLimits(cycle, config, violations);

        // ── 第二步：检查各型腔压力特征是否在允许范围内 ─────────────────────────
        CheckCavityPressureLimits(cycle, config, violations);

        // ── 第三步：根据所有违规项综合判定质量等级 ─────────────────────────────
        var result = DetermineResult(violations);

        // ── 第四步：计算决策置信度（偏差越大，置信度越低）─────────────────────
        double confidence = ComputeConfidence(violations, cycle);

        sw.Stop();
        double latencyMs = sw.Elapsed.TotalMilliseconds;
        // 记录超时警告（目标 10ms）
        if (latencyMs > 10.0)
            _logger.LogWarning("Quality decision latency {LatencyMs:F1}ms exceeds 10ms target for {MachineId} cycle {CycleId}",
                latencyMs, cycle.MachineId, cycle.CycleId);

        // 构建并返回完整的质量决策对象
        return new QualityDecision
        {
            CycleId           = cycle.CycleId,
            MachineId         = cycle.MachineId,
            Result            = result,
            Source            = DecisionSource.EdgeAgent,  // 标明由边缘代理本地判定
            Violations        = violations,
            ConfidenceScore   = confidence,
            DecisionTime      = DateTimeOffset.UtcNow,
            DecidedBy         = "EdgeAgent",
            DecisionLatencyMs = latencyMs                  // 记录决策耗时（ms），用于性能监控
        };
    }

    /// <summary>
    /// 检查机器工艺参数（注射压力、模温、缓冲垫量等）是否超出规格限值。
    /// 遍历配置中所有活跃的参数限值规则，通过参数名称映射找到对应的实际测量值。
    /// </summary>
    private void CheckParameterLimits(InjectionCycle cycle, ProcessMonitoringConfig config, List<QualityViolation> violations)
    {
        var p = cycle.Parameters;

        foreach (var limit in config.ParameterLimits.Where(l => l.IsActive))
        {
            // 根据配置中的参数名称，从周期数据中找到对应的实测值
            double? value = limit.ParameterName switch
            {
                "InjectionPressure" => p.InjectionPressureActualBar,   // 注射压力（Bar）
                "PackingPressure"   => p.PackingPressureActualBar,      // 保压压力（Bar）
                "PackingTime"       => p.PackingTimeActualS,            // 保压时间（秒）
                "CoolingTime"       => p.CoolingTimeActualS,            // 冷却时间（秒）
                "Cushion"           => p.CushionPositionMm,             // 缓冲垫量（mm）
                "NozzleTemp"        => p.NozzleTempActualDegC,          // 喷嘴温度（℃）
                "MoldTempFixed"     => p.MoldTempActualFixedDegC,       // 固定侧模温（℃）
                "MoldTempMoving"    => p.MoldTempActualMovingDegC,      // 移动侧模温（℃）
                "ShotWeight"        => p.ShotWeightActualG,             // 注射重量（克）
                "CycleTime"         => cycle.CycleTimeSeconds,          // 周期时间（秒）
                _ => null                                                // 未知参数名，跳过
            };

            if (value.HasValue)
                CheckLimit(limit, value.Value, violations);
        }
    }

    /// <summary>
    /// 检查各型腔的压力特征值是否超出允许范围。
    /// 对每个型腔检查：峰值压力、曲线面积（充填能量）、充填时间三个关键特征。
    /// 同时检测传感器故障（零压力读数，注射压力正常时不可能出现）。
    /// </summary>
    private void CheckCavityPressureLimits(InjectionCycle cycle, ProcessMonitoringConfig config, List<QualityViolation> violations)
    {
        foreach (var cavRecord in cycle.CavityPressures)
        {
            var f = cavRecord.Features;
            string ctx = $"Cavity{cavRecord.CavityNumber}"; // 型腔上下文标识，例如 "Cavity1"

            // ── 检查峰值压力 ────────────────────────────────────────────────────
            // 找到适用于此型腔（或 "All" 全部型腔）的峰值压力限值配置
            var peakLimit = config.CavityPressureLimits
                .FirstOrDefault(l => l.IsActive &&
                    (l.CavityContext == ctx || l.CavityContext == "All") &&
                    l.ParameterName == "PeakPressure");

            if (peakLimit != null)
                CheckLimit(peakLimit, f.PeakPressureBar, violations, ctx);

            // ── 检查曲线面积（AUC：Area Under Curve，综合反映充填质量） ──────────
            var aucLimit = config.CavityPressureLimits
                .FirstOrDefault(l => l.IsActive &&
                    (l.CavityContext == ctx || l.CavityContext == "All") &&
                    l.ParameterName == "AreaUnderCurve");

            if (aucLimit != null)
                CheckLimit(aucLimit, f.AreaUnderCurveBarMs, violations, ctx);

            // ── 检查充填时间 ────────────────────────────────────────────────────
            var fillTimeLimit = config.CavityPressureLimits
                .FirstOrDefault(l => l.IsActive &&
                    (l.CavityContext == ctx || l.CavityContext == "All") &&
                    l.ParameterName == "FillTime");

            if (fillTimeLimit != null)
                CheckLimit(fillTimeLimit, f.FillTimeMs, violations, ctx);

            // ── 传感器故障检测 ───────────────────────────────────────────────────
            // 判断依据：型腔压力接近零（< 10 Bar），但注射压力正常（> 100 Bar）
            // 这种情况只可能是传感器断线或损坏，而非正常欠注
            if (f.PeakPressureBar < 10.0 && cycle.Parameters.InjectionPressureActualBar > 100)
            {
                violations.Add(new QualityViolation
                {
                    ParameterName = $"CavityPressureSensor",
                    ViolationType = ViolationType.SensorFault,                    // 传感器故障，最严重级别
                    ActualValue   = f.PeakPressureBar,
                    LimitValue    = 10.0,
                    CavityContext = ctx,
                    Description   = $"{ctx}: Sensor failure detected (peak={f.PeakPressureBar:F1} bar with injection pressure {cycle.Parameters.InjectionPressureActualBar:F0} bar)"
                });
            }
        }
    }

    /// <summary>
    /// 将单个参数值与其限值规则比较，若违规则将违规记录添加到列表中。
    /// 违规优先级：超过 USL（废品） > 低于 LSL（废品） > 接近 USL（可疑） > 接近 LSL（可疑）
    /// </summary>
    /// <param name="limit">要检查的限值规则定义</param>
    /// <param name="value">参数的实际测量值</param>
    /// <param name="violations">违规记录列表，有违规时追加到此列表</param>
    /// <param name="cavityCtx">型腔上下文（型腔参数检查时传入，机器参数检查时为空）</param>
    private static void CheckLimit(MonitoringLimits limit, double value, List<QualityViolation> violations, string cavityCtx = "")
    {
        ViolationType? violation = null;

        // 按优先级依次判断：超规格上限 > 低于规格下限 > 接近规格上限 > 接近规格下限
        if (value > limit.UpperSpecLimit)
            violation = ViolationType.AboveUSL;    // 超过规格上限，直接判废品
        else if (value < limit.LowerSpecLimit)
            violation = ViolationType.BelowLSL;    // 低于规格下限，直接判废品
        else if (value > limit.UpperWarnLimit)
            violation = ViolationType.NearUSL;     // 接近规格上限（在警告区），判可疑
        else if (value < limit.LowerWarnLimit)
            violation = ViolationType.NearLSL;     // 接近规格下限（在警告区），判可疑

        if (violation.HasValue)
        {
            violations.Add(new QualityViolation
            {
                ParameterName = limit.ParameterName,
                ViolationType = violation.Value,
                ActualValue   = value,
                // 根据违规方向选择对应的限值（超上限时显示 USL，低下限时显示 LSL）
                LimitValue    = violation.Value == ViolationType.AboveUSL || violation.Value == ViolationType.NearUSL
                    ? limit.UpperSpecLimit : limit.LowerSpecLimit,
                CavityContext = string.IsNullOrEmpty(cavityCtx) ? limit.CavityContext : cavityCtx,
                Description   = $"{limit.ParameterName} {violation}: actual={value:F3} {limit.Unit}, limit={limit.UpperSpecLimit:F3}/{limit.LowerSpecLimit:F3}"
            });
        }
    }

    /// <summary>
    /// 根据所有违规项综合判定最终质量等级。
    /// 判定规则：
    ///   无违规 → Good（合格）
    ///   有超出 USL/LSL 或传感器故障 → Scrap（废品）
    ///   仅有 NearUSL/NearLSL 警告 → Suspect（可疑，需人工复检）
    /// </summary>
    private static QualityResult DetermineResult(List<QualityViolation> violations)
    {
        if (!violations.Any()) return QualityResult.Good;

        // 检查是否有需要直接判废品的严重违规
        bool hasScrapViolation = violations.Any(v =>
            v.ViolationType == ViolationType.AboveUSL   ||  // 超规格上限
            v.ViolationType == ViolationType.BelowLSL   ||  // 低于规格下限
            v.ViolationType == ViolationType.SensorFault);   // 传感器故障

        return hasScrapViolation ? QualityResult.Scrap : QualityResult.Suspect;
    }

    /// <summary>
    /// 计算质量决策的置信度（0.0～1.0）。
    /// 合格品：高置信度 0.98。
    /// 有违规时：根据实际值偏离限值的程度计算，偏差越大置信度越低，最低 0.5。
    /// </summary>
    /// <param name="violations">已发现的所有违规项</param>
    /// <param name="cycle">注射周期对象（预留用于未来增加更复杂的置信度算法）</param>
    /// <returns>置信度分数（0.5～0.98）</returns>
    private static double ComputeConfidence(List<QualityViolation> violations, InjectionCycle cycle)
    {
        if (!violations.Any()) return 0.98; // 无违规：高置信度合格
        // 找最大相对偏差（偏离百分比），偏差越大置信度越低
        double maxDeviation = violations.Max(v => Math.Abs(v.ActualValue - v.LimitValue) / (v.LimitValue != 0 ? Math.Abs(v.LimitValue) : 1));
        return Math.Max(0.5, 1.0 - maxDeviation * 0.5); // 置信度最低不低于 0.5
    }
}
