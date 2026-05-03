using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Enums;
using MoldingPara.Domain.Interfaces;

namespace MoldingPara.Domain.Services;

/// <summary>
/// SPC（统计过程控制）计算器实现类。
/// 提供注塑过程参数的完整统计分析功能：
///   1. ImR（个体-移动极差）控制图计算
///   2. 威斯康辛电气8条判异规则（Western Electric Rules）检验
///   3. 过程能力指数 Cp、Cpk、Pp、Ppk 计算
///   4. EWMA（指数加权移动平均）早期漂移检测
/// 所有方法均为无状态纯函数，线程安全，可在边缘代理中高频并发调用。
/// </summary>
public class SpcCalculator : ISpcCalculator
{
    // ──── ImR 控制图的统计常数（子组大小 n=2 的移动极差图标准常数）────
    // 来源：AIAG SPC手册附录表，n=2时的控制图因子
    private static readonly double D4 = 3.267; // 移动极差UCL系数：R_UCL = D4 × MR-bar（n=2时为3.267）
    private static readonly double D3 = 0.0;   // 移动极差LCL系数：R_LCL = D3 × MR-bar（n=2时为0，即LCL不设下限）
    private static readonly double d2 = 1.128; // 估算σ的无偏修正系数：σ̂ = MR-bar / d2（n=2时为1.128）

    /// <summary>
    /// 计算ImR控制图（个体值-移动极差图），并自动运行威斯康辛电气规则检验。
    /// 步骤：
    ///   1. 计算均值（X-bar）和移动极差均值（MR-bar）；
    ///   2. 用 MR-bar/d2 估算组内标准差（σ_within）；
    ///   3. 计算UCL = X-bar + 3σ，LCL = X-bar - 3σ；
    ///   4. 计算过程能力指数；
    ///   5. 运行8条判异规则并填充Alarms列表。
    /// </summary>
    /// <param name="machineId">机器ID，用于标记控制图和报警归属。</param>
    /// <param name="parameterId">参数名称，如"PeakPressureBar"（峰值压力）。</param>
    /// <param name="values">按时间顺序排列的观测值序列，至少需要2个点。</param>
    /// <param name="usl">规格上限（工程规格，非统计控制限）。</param>
    /// <param name="lsl">规格下限（工程规格，非统计控制限）。</param>
    /// <param name="chartType">控制图类型，默认ImR（适合注塑逐模数据）。</param>
    /// <returns>包含控制限、数据点、报警和过程能力指数的完整控制图对象。</returns>
    public ControlChart Calculate(string machineId, string parameterId, IReadOnlyList<double> values,
        double usl, double lsl, ControlChartType chartType = ControlChartType.ImR)
    {
        if (values.Count < 2)
            return new ControlChart { MachineId = machineId, ParameterName = parameterId, Usl = usl, Lsl = lsl };

        double mean = values.Average(); // 过程均值（中心线）

        // ── 计算移动极差（每相邻两点差值的绝对值）──
        var movingRanges = new double[values.Count - 1];
        for (int i = 1; i < values.Count; i++)
            movingRanges[i - 1] = Math.Abs(values[i] - values[i - 1]);

        double mRbar = movingRanges.Average();         // 移动极差均值
        double sigmaWithin = mRbar / d2;               // 组内短期标准差估计（AIAG标准方法）

        // ── 计算总体标准差（样本标准差，反映长期变异）──
        double sigmaOverall = values.Count > 1
            ? Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1))
            : 0;

        // ── 计算控制限（±3σ，基于组内σ）──
        double ucl = mean + 3 * sigmaWithin; // 控制上限（Upper Control Limit）
        double lcl = mean - 3 * sigmaWithin; // 控制下限（Lower Control Limit）

        var capability = ComputeCapability(mean, sigmaWithin, sigmaOverall, usl, lsl, values.Count);

        // ── 生成数据点列表（含移动极差，用于MR子图显示）──
        var points = values.Select((v, i) => new ControlChartPoint
        {
            CycleId = i,
            Timestamp = DateTimeOffset.UtcNow.AddMinutes(-values.Count + i), // 模拟历史时间戳（实际应传入真实时间）
            Value = v,
            MovingRange = i > 0 ? movingRanges[i - 1] : 0 // 第一个点无移动极差
        }).ToList();

        var chart = new ControlChart
        {
            ChartId = $"{machineId}-{parameterId}",
            MachineId = machineId,
            ParameterName = parameterId,
            ChartType = chartType,
            Mean = mean,
            CenterLine = mean,
            Ucl = ucl,
            Lcl = lcl,
            Usl = usl,
            Lsl = lsl,
            StdDev = sigmaOverall,
            Cp = capability.Cp,
            Cpk = capability.Cpk,
            Ppk = capability.Ppk,
            SampleCount = values.Count,
            DataPoints = points,
            CalculatedAt = DateTimeOffset.UtcNow
        };

        // 最后自动执行威斯康辛电气8条规则检验并填入Alarms
        chart.Alarms = CheckWesternElectricRules(machineId, parameterId, values, chart);
        return chart;
    }

    /// <summary>
    /// 检验威斯康辛电气公司（Western Electric）8条SPC判异规则。
    /// 这些规则在1956年由Western Electric Co.的统计学家制定，是工业SPC的金标准判异准则。
    /// 任何一条规则被触发都说明过程可能不受控，需要工程师分析根本原因并采取措施。
    /// 注意：多条规则可能同时触发，所有触发的报警都会被加入返回列表。
    /// </summary>
    /// <param name="machineId">机器ID，填入生成的SpcAlarm对象。</param>
    /// <param name="parameterId">参数名称，填入生成的SpcAlarm对象。</param>
    /// <param name="values">按时间顺序的观测值序列。</param>
    /// <param name="chart">已计算好的控制图（提供均值、标准差和控制限）。</param>
    /// <returns>所有违规的SPC报警列表；过程完全受控时返回空列表。</returns>
    public List<SpcAlarm> CheckWesternElectricRules(string machineId, string parameterId,
        IReadOnlyList<double> values, ControlChart chart)
    {
        var alarms = new List<SpcAlarm>();
        int n = values.Count;
        double sigma = chart.StdDev > 0 ? chart.StdDev : 1; // 防止标准差为0导致除零
        double mean = chart.CenterLine;

        // ── 规则1：任何单点超出±3σ控制限（UCL/LCL）──
        // 触发概率约0.27%，属于突发性大异常信号，优先级最高
        for (int i = 0; i < n; i++)
        {
            if (values[i] > chart.Ucl || values[i] < chart.Lcl)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule1_BeyondControlLimit,
                    $"Point {i + 1} beyond control limit: {values[i]:F3}", i, values[i]));
        }

        // ── 规则2：连续9点全部落在中心线同侧 ──
        // 概率约1/256≈0.39%，表明均值发生了持续性偏移（如温度缓慢漂移）
        for (int i = 8; i < n; i++)
        {
            bool allAbove = true, allBelow = true;
            for (int j = i - 8; j <= i; j++)
            {
                if (values[j] <= mean) allAbove = false; // 有一个不在上方则取消allAbove
                if (values[j] >= mean) allBelow = false; // 有一个不在下方则取消allBelow
            }
            if (allAbove || allBelow)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule2_NineConsecutiveSameSide,
                    $"9 consecutive points same side of centerline ending at point {i + 1}", i, values[i]));
        }

        // ── 规则3：连续6点单调递增或递减（线性趋势） ──
        // 表明过程正在向某一方向系统性漂移（如螺杆磨损导致缓冲量持续减小）
        for (int i = 5; i < n; i++)
        {
            bool ascending = true, descending = true;
            for (int j = i - 4; j <= i; j++)
            {
                if (values[j] <= values[j - 1]) ascending = false;  // 有一个没上升则非单调递增
                if (values[j] >= values[j - 1]) descending = false; // 有一个没下降则非单调递减
            }
            if (ascending || descending)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule3_SixConsecutiveTrend,
                    $"6 consecutive trending points ending at {i + 1}", i, values[i]));
        }

        // ── 规则4：连续14点交替上下波动（锯齿形）──
        // 暗示数据来自两个交替出现的不同总体（如多穴模具、双班制参数差异）
        for (int i = 13; i < n; i++)
        {
            bool alternating = true;
            for (int j = i - 12; j <= i; j++)
            {
                bool curAbove  = values[j]     > mean;
                bool prevAbove = values[j - 1] > mean;
                if (curAbove == prevAbove) { alternating = false; break; } // 相邻两点在同侧则不是交替
            }
            if (alternating)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule4_FourteenAlternating,
                    $"14 consecutive alternating points ending at {i + 1}", i, values[i]));
        }

        // ── 规则5：连续3点中有2点落在同侧±2σ以外 ──
        // 表明过程均值可能刚发生了约2σ量级的跳变，是规则1的更早期预警
        for (int i = 2; i < n; i++)
        {
            int beyondTwo = 0;
            for (int j = i - 2; j <= i; j++)
            {
                if (Math.Abs(values[j] - mean) > 2 * sigma) beyondTwo++;
            }
            if (beyondTwo >= 2)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule5_TwoBeyondTwoSigma,
                    $"2 of 3 points beyond 2-sigma at point {i + 1}", i, values[i]));
        }

        // ── 规则6：连续5点中有4点落在同侧±1σ以外 ──
        // 比规则2更早发现均值偏移，适合检测约1.5σ的中等偏移
        for (int i = 4; i < n; i++)
        {
            int aboveOneSigma = 0, belowOneSigma = 0;
            for (int j = i - 4; j <= i; j++)
            {
                if (values[j] > mean + sigma) aboveOneSigma++;
                if (values[j] < mean - sigma) belowOneSigma++;
            }
            if (aboveOneSigma >= 4 || belowOneSigma >= 4)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule6_FourBeyondOneSigma,
                    $"4 of 5 points beyond 1-sigma ending at {i + 1}", i, values[i]));
        }

        // ── 规则7：连续15点全部落在±1σ以内（过于集中）──
        // 看似"超稳定"，实际可能是数据被分层、传感器精度不足或人为篡改，需排查
        for (int i = 14; i < n; i++)
        {
            bool allWithin = true;
            for (int j = i - 14; j <= i; j++)
            {
                if (Math.Abs(values[j] - mean) >= sigma) { allWithin = false; break; }
            }
            if (allWithin)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule7_FifteenWithinOneSigma,
                    $"15 consecutive points within 1-sigma ending at {i + 1}", i, values[i]));
        }

        // ── 规则8：连续8点全部落在±1σ以外（两侧均有）──
        // 暗示过程分布为双峰（bimodal），常见于多穴模具穴间差异或两班次工艺差异
        for (int i = 7; i < n; i++)
        {
            bool allOutside = true;
            for (int j = i - 7; j <= i; j++)
            {
                if (Math.Abs(values[j] - mean) <= sigma) { allOutside = false; break; }
            }
            if (allOutside)
                alarms.Add(CreateAlarm(machineId, parameterId, SpcRuleViolation.Rule8_EightBeyondOneSigma,
                    $"8 consecutive points outside 1-sigma ending at {i + 1}", i, values[i]));
        }

        return alarms;
    }

    /// <summary>
    /// 计算过程能力指数（Cp、Cpk、Pp、Ppk）。
    /// Cp/Cpk 用组内σ（短期能力），反映过程在受控状态下的潜在能力；
    /// Pp/Ppk 用总体σ（长期性能），反映实际生产中包含所有变异源的综合表现。
    /// 能力分级规则（基于Cpk）：
    ///   ≥1.67 → Excellent（优秀，六西格玛水平）
    ///   ≥1.33 → Capable（合格，推荐最低标准）
    ///   ≥1.00 → Marginal（边缘，需改进）
    ///   &lt;1.00 → Incapable（不合格，必须立即改善工艺）
    /// </summary>
    /// <param name="mean">过程均值。</param>
    /// <param name="stdDevWithin">组内短期标准差（由MR-bar/d2估算）。</param>
    /// <param name="stdDevOverall">总体长期标准差（样本标准差）。</param>
    /// <param name="usl">规格上限。</param>
    /// <param name="lsl">规格下限。</param>
    /// <param name="sampleCount">参与计算的样本总数。</param>
    /// <returns>包含所有能力指数和能力等级分类字符串的 ProcessCapability 对象。</returns>
    public ProcessCapability ComputeCapability(double mean, double stdDevWithin, double stdDevOverall,
        double usl, double lsl, int sampleCount)
    {
        // Cp = 规格宽度 / 6σ（仅考虑过程宽度，不考虑均值是否居中）
        double cp = stdDevWithin > 0 ? (usl - lsl) / (6 * stdDevWithin) : 0;
        // Cpk = Min(上偏移能力, 下偏移能力)，综合考虑均值偏移
        double cpkUpper = stdDevWithin > 0 ? (usl - mean) / (3 * stdDevWithin) : 0;
        double cpkLower = stdDevWithin > 0 ? (mean - lsl) / (3 * stdDevWithin) : 0;
        double cpk = Math.Min(cpkUpper, cpkLower);

        // Pp、Ppk 同理，但使用总体σ（包含班次间、批次间等长期变异）
        double pp = stdDevOverall > 0 ? (usl - lsl) / (6 * stdDevOverall) : 0;
        double ppkUpper = stdDevOverall > 0 ? (usl - mean) / (3 * stdDevOverall) : 0;
        double ppkLower = stdDevOverall > 0 ? (mean - lsl) / (3 * stdDevOverall) : 0;
        double ppk = Math.Min(ppkUpper, ppkLower);

        // 根据Cpk值给出能力等级文字标签（供HMI看板显示）
        string capClass = cpk >= 1.67 ? "Excellent" : cpk >= 1.33 ? "Capable" : cpk >= 1.0 ? "Marginal" : "Incapable";

        return new ProcessCapability
        {
            Mean = mean, StdDevWithin = stdDevWithin, StdDevOverall = stdDevOverall,
            Usl = usl, Lsl = lsl, SampleCount = sampleCount,
            Cp = cp, Cpk = cpk, Ppk = ppk, Pp = pp,
            CapabilityClass = capClass, CalculatedAt = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// 计算EWMA（指数加权移动平均）控制图数据，用于早期过程漂移检测。
    /// EWMA的优势：对均值的小幅持续漂移（0.5~1.5σ）比ImR图敏感得多，
    /// 适合注塑中常见的料筒温度缓慢漂移、螺杆磨损导致的缓冲量趋势变化等场景。
    /// 控制限公式：UCL/LCL = X-bar ± L × σ_within × √(λ/(2-λ))
    /// （渐近EWMA控制限，适用于足够长的数据序列）。
    /// 重要：σ使用组内σ（移动极差法估算），而非总体σ，
    /// 这是因为总体σ会被过程偏移本身膨胀，导致漂移被误判为"正常波动"而漏检。
    /// </summary>
    /// <param name="values">按时间顺序排列的观测值序列，至少需要2个点。</param>
    /// <param name="lambda">EWMA平滑系数λ，范围(0,1]，默认0.2。
    ///   越小：历史权重越大，对小漂移越敏感，但对突变响应越慢；
    ///   越大：当前值权重越大，对突变敏感，接近ImR图的性能。</param>
    /// <param name="L">控制限宽度系数，默认3.0（对应99.7%置信区间）。</param>
    /// <returns>
    ///   EwmaValues：每个时间点的EWMA平滑值数组；
    ///   EwmaUcl：EWMA控制上限；
    ///   EwmaLcl：EWMA控制下限。
    /// </returns>
    public (double[] EwmaValues, double EwmaUcl, double EwmaLcl) ComputeEwma(
        IReadOnlyList<double> values, double lambda = 0.2, double L = 3.0)
    {
        if (values.Count < 2)
            return (Array.Empty<double>(), 0, 0);

        double mean = values.Average();

        // ── 使用移动极差法估算组内σ（而非总体σ，原因见方法注释）──
        var movingRanges = new double[values.Count - 1];
        for (int i = 1; i < values.Count; i++)
            movingRanges[i - 1] = Math.Abs(values[i] - values[i - 1]);
        double mRbar = movingRanges.Average();
        double sigmaWithin = mRbar / d2; // d2=1.128（n=2的无偏修正系数）

        // ── 计算EWMA序列（递推公式：Z_i = λ × X_i + (1-λ) × Z_{i-1}）──
        var ewma = new double[values.Count];
        ewma[0] = mean; // 初始值设为过程均值（标准推荐做法，避免启动偏差）

        for (int i = 1; i < values.Count; i++)
            ewma[i] = lambda * values[i] + (1 - lambda) * ewma[i - 1];

        // ── 计算渐近EWMA控制限 ──
        // σ_EWMA = σ_within × √(λ/(2-λ))：这是EWMA统计量在稳态下的标准差
        double ewmaSigma = sigmaWithin * Math.Sqrt(lambda / (2.0 - lambda));
        double ucl = mean + L * ewmaSigma;
        double lcl = mean - L * ewmaSigma;

        return (ewma, ucl, lcl);
    }

    /// <summary>
    /// 内部辅助方法：创建一个SPC报警对象。
    /// 将创建逻辑集中在此处，避免在8条规则检验代码中重复构造代码。
    /// </summary>
    /// <param name="machineId">机器ID。</param>
    /// <param name="paramName">参数名称。</param>
    /// <param name="rule">触发的判异规则类型。</param>
    /// <param name="description">人类可读的报警描述文字。</param>
    /// <param name="pointIdx">触发报警的最后一个数据点的索引（基于0的位置）。</param>
    /// <param name="value">该数据点的实际测量值。</param>
    /// <returns>已填充好各字段的 SpcAlarm 对象。</returns>
    private static SpcAlarm CreateAlarm(string machineId, string paramName, SpcRuleViolation rule,
        string description, int pointIdx, double value)
    {
        return new SpcAlarm
        {
            MachineId = machineId,
            ParameterName = paramName,
            Rule = rule,
            Description = description,
            DetectedAt = DateTimeOffset.UtcNow,
            // 将触发点信息包装成单元素列表，HMI可据此在控制图上高亮显示触发点
            TriggerPoints = new List<ControlChartPoint> { new() { CycleId = pointIdx, Value = value, Timestamp = DateTimeOffset.UtcNow } }
        };
    }
}
