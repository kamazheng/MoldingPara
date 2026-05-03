using MoldingPara.EdgeAgent.Desktop.Models;

namespace MoldingPara.EdgeAgent.Desktop.Services;

/// <summary>
/// 质量违规记录，描述单个参数的违规详情。
/// 来源于 EdgeAgent 的 LocalQualityEvaluator 设计，适配 Desktop 模型。
/// </summary>
public class QualityViolationRecord
{
    /// <summary>违规参数名称（中文），例如"注射压力"</summary>
    public string ParameterName { get; set; } = "";

    /// <summary>违规类型：AboveUSL / BelowLSL / NearUSL / NearLSL / SensorFault</summary>
    public string ViolationType { get; set; } = "";

    /// <summary>参数实际测量值</summary>
    public double ActualValue { get; set; }

    /// <summary>被违反的限值（超上限时为USL，低下限时为LSL）</summary>
    public double LimitValue { get; set; }

    /// <summary>违规描述文字</summary>
    public string Description { get; set; } = "";
}

/// <summary>
/// 质量评估结果，包含判定结论、分拣仓位、违规详情和置信度。
/// </summary>
public class QualityEvaluation
{
    /// <summary>质量结果：Good / Suspect / Scrap</summary>
    public string Result { get; set; } = "Good";

    /// <summary>分拣目标仓位：1=合格 2=废品 3=疑似</summary>
    public int SortingBin { get; set; } = 1;

    /// <summary>所有违规记录</summary>
    public List<QualityViolationRecord> Violations { get; set; } = new();

    /// <summary>置信度（0.5~0.98），偏差越大置信度越低</summary>
    public double Confidence { get; set; } = 0.98;

    /// <summary>评估耗时（毫秒）</summary>
    public double LatencyMs { get; set; }
}

/// <summary>
/// 嵌入式质量评估引擎 —— 合并了原 EdgeAgent 的 LocalQualityEvaluator 核心逻辑。
///
/// 职责：
///   1. 将周期数据的工艺参数与激活配置的规格限逐一比较
///   2. 检测传感器故障（型腔压力为零但注射压力正常）
///   3. 根据违规类型判定最终质量等级（Good/Suspect/Scrap）
///   4. 计算判定置信度
///   5. 生成分拣命令（料仓编号）
///
/// 设计目标（继承自 EdgeAgent）：
///   - 纯内存运算，无网络/数据库依赖
///   - 执行时间 &lt; 10ms
///   - Fail-Safe：异常时降级为 Suspect，不漏过废品
/// </summary>
public class QualityEngine
{
    private readonly RecipeService _recipeService;

    // 规格限类型别名，方便阅读
    private record struct SpecEntry(string Name, double Lsl, double Nominal, double Usl, double WarnMargin);

    /// <summary>每台机器的激活规格限缓存（machineId → 规格限数组）</summary>
    private readonly Dictionary<string, SpecEntry[]> _specsByMachine = new();

    /// <summary>参数名 → 参数值提取函数映射</summary>
    private static readonly Dictionary<string, Func<CycleRecord, double>> _paramExtractors = new()
    {
        ["注射压力"] = r => r.InjectionPressureBar,
        ["保压压力"] = r => r.PackingPressureBar,
        ["缓冲量"]   = r => r.CushionMm,
        ["循环时间"] = r => r.CycleTimeSeconds,
        ["喷嘴温度"] = r => r.NozzleTempDegC,
    };

    public QualityEngine(RecipeService recipeService)
    {
        _recipeService = recipeService;
        ReloadSpecLimits();
    }

    /// <summary>
    /// 从配方文件重新加载所有机台的规格限缓存。
    /// 每台机台取自己的激活配方；如果没有专属激活配方则用通用激活配方。
    /// 当用户激活新配方时调用。
    /// </summary>
    public void ReloadSpecLimits()
    {
        _specsByMachine.Clear();
        var recipes = _recipeService.Load();

        // 收集所有出现过的机台ID（包括空字符串通用配方）
        var machineIds = recipes.Select(r => r.MachineId).Distinct().ToList();

        foreach (var machineId in machineIds)
        {
            // 优先取该机台专属激活配方，没有则取通用激活配方
            var active = recipes.FirstOrDefault(r => r.IsActive && r.MachineId == machineId)
                      ?? (string.IsNullOrEmpty(machineId)
                          ? null
                          : recipes.FirstOrDefault(r => r.IsActive && string.IsNullOrEmpty(r.MachineId)));

            if (active?.ParameterLimits is { Count: > 0 } limits)
            {
                _specsByMachine[machineId] = limits.Select(lim =>
                {
                    double range = lim.Usl - lim.Lsl;
                    double warnMargin = range * 0.1;
                    return new SpecEntry(lim.Name, lim.Lsl, lim.Nominal, lim.Usl, warnMargin);
                }).ToArray();
            }
        }
    }

    /// <summary>
    /// 对单个注射周期进行全面质量评估。
    /// 评估步骤：
    ///   1. 检查所有工艺参数是否在规格限范围内
    ///   2. 检测型腔传感器故障
    ///   3. 综合判定质量等级
    ///   4. 计算置信度
    ///   5. 确定分拣仓位
    /// </summary>
    /// <param name="record">待评估的周期记录</param>
    /// <returns>质量评估结果（含违规详情和置信度）</returns>
    public QualityEvaluation Evaluate(CycleRecord record)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            var violations = new List<QualityViolationRecord>();

            // 查找本机台的规格限，优先机台专属，fallback 通用
            if (!_specsByMachine.TryGetValue(record.MachineId, out var activeSpecs))
                _specsByMachine.TryGetValue(string.Empty, out activeSpecs);
            activeSpecs ??= Array.Empty<SpecEntry>();

            // ── 第一步：检查工艺参数规格限 ──────────────────────────────
            foreach (var spec in activeSpecs)
            {
                if (!_paramExtractors.TryGetValue(spec.Name, out var extractor))
                    continue;

                double value = extractor(record);
                CheckLimit(spec.Name, value, spec.Lsl, spec.Usl, spec.WarnMargin, violations);

            }

            // ── 第二步：检测型腔传感器故障（来自 EdgeAgent 的 LocalQualityEvaluator）──
            // 原理：型腔压力接近零（< 10 Bar），但注射压力正常（> 100 Bar），
            // 只可能是传感器断线，而非正常欠注
            if (record.CavityFeatures.Count > 0 && record.InjectionPressureBar > 100)
            {
                foreach (var cav in record.CavityFeatures)
                {
                    if (cav.PeakPressureBar < 10.0)
                    {
                        violations.Add(new QualityViolationRecord
                        {
                            ParameterName = $"型腔{cav.CavityNumber}传感器",
                            ViolationType = "SensorFault",
                            ActualValue = cav.PeakPressureBar,
                            LimitValue = 10.0,
                            Description = $"型腔{cav.CavityNumber}: 传感器故障 (峰值={cav.PeakPressureBar:F1}Bar, 注射压力={record.InjectionPressureBar:F0}Bar)"
                        });
                    }
                }
            }

            // ── 第三步：综合判定质量等级 ─────────────────────────────────
            string result;
            if (violations.Count == 0)
            {
                result = "Good";
            }
            else
            {
                // 有超规格限或传感器故障 → 废品；仅有警告区违规 → 疑似
                bool hasScrap = violations.Any(v =>
                    v.ViolationType is "AboveUSL" or "BelowLSL" or "SensorFault");
                result = hasScrap ? "Scrap" : "Suspect";
            }

            // ── 第四步：计算置信度 ──────────────────────────────────────
            double confidence = ComputeConfidence(violations);

            // ── 第五步：确定分拣仓位 ────────────────────────────────────
            int sortingBin = result switch
            {
                "Good"    => 1, // 合格品仓
                "Suspect" => 3, // 疑似品仓（待复检）
                _         => 2  // 废品仓
            };

            sw.Stop();
            return new QualityEvaluation
            {
                Result = result,
                SortingBin = sortingBin,
                Violations = violations,
                Confidence = confidence,
                LatencyMs = sw.Elapsed.TotalMilliseconds
            };
        }
        catch
        {
            // ── Fail-Safe：异常时降级为疑似，不漏过废品 ────────────────
            sw.Stop();
            return new QualityEvaluation
            {
                Result = "Suspect",
                SortingBin = 3,
                Confidence = 0.5,
                LatencyMs = sw.Elapsed.TotalMilliseconds
            };
        }
    }

    /// <summary>
    /// 将单个参数值与规格限比较，发现违规时追加到违规列表。
    /// 优先级：超USL(废品) > 低LSL(废品) > 接近USL(疑似) > 接近LSL(疑似)。
    /// </summary>
    private static void CheckLimit(string paramName, double value,
        double lsl, double usl, double warnMargin, List<QualityViolationRecord> violations)
    {
        string? violationType = null;
        double limitValue = 0;

        if (value > usl)
        {
            violationType = "AboveUSL";
            limitValue = usl;
        }
        else if (value < lsl)
        {
            violationType = "BelowLSL";
            limitValue = lsl;
        }
        else if (value > usl - warnMargin)
        {
            violationType = "NearUSL";
            limitValue = usl;
        }
        else if (value < lsl + warnMargin)
        {
            violationType = "NearLSL";
            limitValue = lsl;
        }

        if (violationType != null)
        {
            violations.Add(new QualityViolationRecord
            {
                ParameterName = paramName,
                ViolationType = violationType,
                ActualValue = value,
                LimitValue = limitValue,
                Description = $"{paramName} {violationType}: 实际={value:F2}, 限值={limitValue:F2}"
            });
        }
    }

    /// <summary>
    /// 计算质量决策的置信度（来自 EdgeAgent 的 LocalQualityEvaluator）。
    /// 合格品：高置信度 0.98。
    /// 有违规：根据实际值偏离限值的程度计算，偏差越大置信度越低，最低 0.5。
    /// </summary>
    private static double ComputeConfidence(List<QualityViolationRecord> violations)
    {
        if (violations.Count == 0) return 0.98;
        double maxDeviation = violations.Max(v =>
            Math.Abs(v.ActualValue - v.LimitValue) / (v.LimitValue != 0 ? Math.Abs(v.LimitValue) : 1));
        return Math.Max(0.5, 1.0 - maxDeviation * 0.5);
    }
}
