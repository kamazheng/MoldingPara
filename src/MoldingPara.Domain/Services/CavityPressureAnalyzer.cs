using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Interfaces;

namespace MoldingPara.Domain.Services;

/// <summary>
/// 腔内压力曲线分析器实现类。
/// 提供注塑机腔内压力信号的完整处理管线：
///   1. 噪声滤波（移动平均，窗口5点）
///   2. 基线漂移补偿（前50个安静点的中位数基线）
///   3. 特征提取（峰值、面积、填充时间、浇口冻封时间等10个特征）
///   4. 异常检测（余弦相似度与参考曲线比较）
///   5. 包络线监控（RJG eDart 风格的上下带检验）
/// 所有公共方法均为纯函数（无副作用），支持并发调用。
/// </summary>
public class CavityPressureAnalyzer : ICavityPressureAnalyzer
{
    /// <summary>
    /// 对原始压力数据施加移动平均低通滤波器，去除高频噪声。
    /// 窗口大小5点、采样率1000Hz，相当于5ms平均，
    /// 与 Kistler CoMo Injection 仪器的硬件抗混叠滤波器参数匹配。
    /// 使用累加和（Running Sum）实现，时间复杂度 O(n)，避免重复求和。
    /// </summary>
    /// <param name="raw">原始压力数据数组，单位：Bar。</param>
    /// <param name="windowSize">滑动窗口大小（点数），默认5。</param>
    /// <returns>滤波后的压力数组，长度与输入相同。若输入长度小于窗口则直接返回原数组。</returns>
    public static float[] ApplyNoiseFilter(float[] raw, int windowSize = 5)
    {
        if (raw.Length < windowSize) return raw;
        var filtered = new float[raw.Length];
        double sum = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            // 将当前点加入滑动窗口求和
            sum += raw[i];
            // 当窗口已满时，减去最早离开窗口的那个点
            if (i >= windowSize) sum -= raw[i - windowSize];
            // 用实际窗口内的点数（刚开始时点数不足windowSize）计算平均
            int count = Math.Min(i + 1, windowSize);
            filtered[i] = (float)(sum / count);
        }
        return filtered;
    }

    /// <summary>
    /// 补偿传感器的零点基线漂移（Baseline Drift Compensation）。
    /// 取曲线开头若干个"安静点"（注射尚未开始，型腔压力应为0）的中位数作为基线偏移量，
    /// 然后从整条曲线中减去该偏移，使基线回到0 Bar。
    /// 若基线偏移量小于0.5 Bar（传感器精度范围内的正常偏差），则不做修正，直接返回原数组。
    /// </summary>
    /// <param name="pressures">原始压力数组，单位：Bar。</param>
    /// <param name="quietSamples">用于估算基线的前N个安静点，默认取前50个点（1kHz下约50ms，注射启动前）。</param>
    /// <returns>基线补偿后的压力数组，所有值经 Max(0, v-baseline) 截断到非负值。</returns>
    public static float[] CompensateBaselineDrift(float[] pressures, int quietSamples = 50)
    {
        if (pressures.Length < quietSamples) return pressures;
        // 取前N个点排序后取中位数，比均值更抗偶发脉冲干扰
        var baseline = pressures.Take(quietSamples).OrderBy(x => x).ToArray();
        float median = baseline[quietSamples / 2];
        if (Math.Abs(median) < 0.5f) return pressures; // 基线漂移可忽略，不做处理
        var corrected = new float[pressures.Length];
        for (int i = 0; i < pressures.Length; i++)
            corrected[i] = Math.Max(0f, pressures[i] - median); // 截断到非负，物理上压力不可能为负
        return corrected;
    }

    /// <summary>
    /// 从腔内压力曲线中提取10个关键特征量。
    /// 处理流程：基线补偿 → 噪声滤波 → 特征计算。
    /// 若曲线为空（SampleCount=0）则返回全零的默认特征对象。
    /// </summary>
    /// <param name="curve">已采集的原始压力曲线。</param>
    /// <returns>包含峰值压力、填充时间、曲线积分等10个特征量的对象。</returns>
    public CavityPressureFeatures ExtractFeatures(CavityPressureCurve curve)
    {
        if (curve.SampleCount == 0 || curve.PressureBar.Length == 0)
            return new CavityPressureFeatures();

        // ── 步骤1：信号调理（先补偿基线漂移，再滤波去噪）──
        var pressures = ApplyNoiseFilter(CompensateBaselineDrift(curve.PressureBar));
        var times = curve.TimestampsMs;
        int n = Math.Min(pressures.Length, times.Length); // 防止两个数组长度不一致

        // ── 步骤2：找峰值压力及对应时间索引 ──
        float peak = float.MinValue;
        int peakIdx = 0;
        for (int i = 0; i < n; i++)
        {
            if (pressures[i] > peak) { peak = pressures[i]; peakIdx = i; }
        }

        // ── 步骤3：计算曲线下面积（梯形积分法） ──
        // 每两个相邻点之间形成一个梯形，面积 = (p[i]+p[i-1])/2 × (t[i]-t[i-1])
        double auc = 0;
        for (int i = 1; i < n; i++)
        {
            double dt = times[i] - times[i - 1];
            auc += (pressures[i] + pressures[i - 1]) * 0.5 * dt;
        }

        // ── 步骤4：确定填充起始点（压力首次超过5 Bar的时刻） ──
        // 5 Bar 是区分"注射开始"与"传感器噪声"的经验阈值
        int fillStart = 0;
        for (int i = 0; i < n; i++)
        {
            if (pressures[i] > 5f) { fillStart = i; break; }
        }
        double fillTimeMs = times[peakIdx] - times[fillStart]; // 填充时间 = 从5Bar到峰值的时长

        // ── 步骤5：计算压力上升速率（平均斜率）──
        double riseRate = fillTimeMs > 0 ? (peak - pressures[fillStart]) / fillTimeMs : 0;

        // ── 步骤6：检测浇口冻封点（Gate Freeze Point）──
        // 浇口冻封特征：峰值后的压力下降曲线中，二阶导数符号发生改变（凸→凹），
        // 表明熔料补充流动停止，浇口已完全凝固。
        // 最多向后搜索1000个采样点（1kHz下约1秒），避免在噪声段误判
        int gateIdx = peakIdx;
        for (int i = peakIdx + 1; i < n - 1 && i < peakIdx + 1000; i++)
        {
            float d1 = pressures[i] - pressures[i - 1];     // 一阶差分（当前斜率）
            float d2 = pressures[i + 1] - pressures[i];     // 下一步斜率
            if (d1 < 0 && d2 > d1 * 0.5f)  // 下降速率开始减缓，即二阶导数由负转正
            {
                gateIdx = i;
                break;
            }
        }

        // ── 步骤7：计算峰值后最大压力下降速率 ──
        double maxDropRate = 0;
        for (int i = peakIdx + 1; i < n; i++)
        {
            double dt = times[i] - times[i - 1];
            if (dt > 0)
            {
                double rate = Math.Abs((pressures[i] - pressures[i - 1]) / dt);
                if (rate > maxDropRate) maxDropRate = rate;
            }
        }

        // ── 步骤8：组装并返回特征对象 ──
        return new CavityPressureFeatures
        {
            PeakPressureBar = peak,
            TimeToPeakMs = times[peakIdx],
            AreaUnderCurveBarMs = auc,
            FillTimeMs = fillTimeMs,
            PressureRiseRateBarPerMs = riseRate,
            GateFreezingTimeMs = times[gateIdx],
            PressureAtGateFreezeBar = pressures[gateIdx],
            MaxPressureDropRateBarPerMs = maxDropRate,
            PackingEndPressureBar = n > 0 ? pressures[n - 1] : 0,
            // 切换点压力近似取峰值索引中点处的压力（简化估算，非精确V/P切换位置）
            PressureAtSwitchoverBar = peakIdx > 0 ? pressures[peakIdx / 2] : 0
        };
    }

    /// <summary>
    /// 判断实际曲线与参考曲线的形态差异是否超出容差。
    /// 通过余弦相似度衡量曲线形态（而非幅度），
    /// 将相似度阈值设为 1 - tolerancePct/100，低于阈值则判为异常。
    /// 例如：tolerancePct=10，则相似度低于0.90时报异常。
    /// </summary>
    /// <param name="actual">本次实际采集的压力曲线。</param>
    /// <param name="reference">黄金参考曲线；若为null或空则不做比较，直接返回false（不报异常）。</param>
    /// <param name="tolerancePct">允许的形态偏差百分比，范围建议5~20。</param>
    /// <returns>true=曲线异常，false=曲线形态在容差范围内。</returns>
    public bool IsAnomalous(CavityPressureCurve actual, CavityPressureCurve? reference, double tolerancePct)
    {
        if (reference == null || reference.SampleCount == 0) return false;
        double similarity = ComputeCosineSimilarity(actual, reference);
        double threshold = 1.0 - (tolerancePct / 100.0); // 将百分比容差转换为余弦相似度下限
        return similarity < threshold;
    }

    /// <summary>
    /// 计算压力曲线在指定时间窗口内的积分（曲线下面积，Bar·ms）。
    /// 仅统计时间戳落在 [startMs, endMs] 区间内的相邻点对形成的梯形面积。
    /// 常用于单独分析填充段积分（startMs=0, endMs=填充结束时间）
    /// 或保压段积分（startMs=峰值时间, endMs=保压结束时间）。
    /// </summary>
    /// <param name="curve">压力曲线。</param>
    /// <param name="startMs">积分起始时间（ms），含边界，默认0。</param>
    /// <param name="endMs">积分结束时间（ms），含边界，默认到曲线末尾。</param>
    /// <returns>指定时间段内的曲线积分值，单位：Bar·ms。</returns>
    public double ComputeIntegral(CavityPressureCurve curve, float startMs = 0f, float endMs = float.MaxValue)
    {
        double auc = 0;
        var p = curve.PressureBar;
        var t = curve.TimestampsMs;
        int n = Math.Min(p.Length, t.Length);
        for (int i = 1; i < n; i++)
        {
            // 只累加完全落在时间窗口内的区间
            if (t[i - 1] >= startMs && t[i] <= endMs)
                auc += (p[i] + p[i - 1]) * 0.5 * (t[i] - t[i - 1]);
        }
        return auc;
    }

    /// <summary>
    /// 从一批合格品曲线中构建上下包络线带（Envelope Bands）。
    /// 算法步骤：
    ///   1. 将所有合格品曲线重采样到统一的 resampledLength 个点（按比例索引映射）；
    ///   2. 对每个采样点，取所有曲线在该点的最大值（upper）和最小值（lower）；
    ///   3. 在最大-最小范围基础上额外增加3%的裕量（至少1 Bar），避免因极端样本引起误报。
    /// 此方法比全局±%容差更精确：填充段允许更大波动，保压末段允许更小波动。
    /// </summary>
    /// <param name="goodCurves">历史合格品压力曲线集合，建议30条以上以获得稳健的包络线。</param>
    /// <param name="resampledLength">输出包络线的点数，默认500点。</param>
    /// <returns>(Upper, Lower) 上包络线和下包络线数组，长度均为 resampledLength。</returns>
    public (float[] Upper, float[] Lower) ComputeEnvelope(IReadOnlyList<CavityPressureCurve> goodCurves, int resampledLength = 500)
    {
        if (goodCurves.Count == 0)
            return (Array.Empty<float>(), Array.Empty<float>());

        var upper = new float[resampledLength];
        var lower = new float[resampledLength];

        // 初始化：upper 设为极小值，lower 设为极大值，以便后续正常取Max/Min
        for (int i = 0; i < resampledLength; i++)
        {
            upper[i] = float.MinValue;
            lower[i] = float.MaxValue;
        }

        // 遍历每条合格品曲线，按索引比例重采样后更新包络线
        foreach (var curve in goodCurves)
        {
            int srcLen = curve.PressureBar.Length;
            if (srcLen == 0) continue;
            for (int i = 0; i < resampledLength; i++)
            {
                // 按比例将目标索引映射到源曲线索引（最近邻重采样）
                int srcIdx = i * srcLen / resampledLength;
                float val = curve.PressureBar[srcIdx];
                if (val > upper[i]) upper[i] = val;
                if (val < lower[i]) lower[i] = val;
            }
        }

        // 在上下包络线各自加减3%裕量（但最小裕量为1 Bar），减少边界误报
        for (int i = 0; i < resampledLength; i++)
        {
            float range = upper[i] - lower[i];
            float margin = Math.Max(range * 0.03f, 1f); // 至少1 Bar裕量，避免零范围段过于严苛
            upper[i] += margin;
            lower[i] = Math.Max(0f, lower[i] - margin); // 物理约束：压力不能为负
        }

        return (upper, lower);
    }

    /// <summary>
    /// 计算两条压力曲线之间的余弦相似度（Cosine Similarity）。
    /// 原理：将曲线视为高维向量，计算两向量夹角的余弦值。
    ///   - 结果=1.0：两曲线完全同形（可以幅度不同，但形状完全一致）；
    ///   - 结果=0.0：两曲线正交（形状完全不相关）；
    ///   - 短射、过保压等缺陷的余弦相似度通常低于0.85。
    /// 性能优化：最多取500个采样点进行计算，避免大数组运算拖慢实时判定。
    /// </summary>
    /// <param name="a">曲线A（通常为实际曲线）。</param>
    /// <param name="b">曲线B（通常为参考曲线）。</param>
    /// <returns>余弦相似度，范围 [0, 1]。若其中一条曲线全零则返回0（视为无关）。</returns>
    public double ComputeCosineSimilarity(CavityPressureCurve a, CavityPressureCurve b)
    {
        // 取两条曲线中较短者的长度，但最多500点（性能上限）
        int n = Math.Min(a.PressureBar.Length, 500);
        if (n == 0) return 1.0; // 无数据时保守地认为相似（不报异常）

        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < n; i++)
        {
            // 将两条曲线分别重采样到n个点，进行对应点乘积计算
            int idxA = i * a.PressureBar.Length / n;
            int idxB = i * b.PressureBar.Length / n;
            double va = a.PressureBar[idxA];
            double vb = b.PressureBar[idxB];
            dot += va * vb;     // 累加内积
            normA += va * va;   // 曲线A的模的平方
            normB += vb * vb;   // 曲线B的模的平方
        }
        // 任一曲线为全零向量则无法计算相似度，返回0（最不相似）
        if (normA == 0 || normB == 0) return 0;
        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB)); // 余弦值 = 内积 / (|A| × |B|)
    }
}
