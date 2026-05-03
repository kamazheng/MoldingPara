namespace MoldingPara.Simulator.Simulation;

/// <summary>
/// 模腔压力曲线生成器。
/// 负责根据工艺参数配置（CavityPressureProfile）和当前故障状态（FaultState），
/// 生成物理上真实可信的模腔压力时间序列。
///
/// 压力曲线分为以下几个阶段：
///   1. 合模阶段：压力为零（锁模力建立，熔体尚未进入型腔）
///   2. 充填阶段：Sigmoid（S 形）压力快速上升，模拟熔体前锋推进填满型腔
///   3. 保压阶段：压力从峰值平滑过渡到保压设定值，然后缓慢衰减（熔体固化补缩）
///   4. 冷却阶段：压力指数衰减至接近零（制品冷却收缩，型腔压力释放）
///   5. 开模阶段：压力为零（模具打开，制品顶出前）
///   6. 顶出阶段：短暂的小幅压力脉冲（顶出针推出制品产生的微小信号）
///   7. 待机阶段：压力为零（螺杆预塑计量，等待下一模）
///
/// 使用 Box-Muller 变换生成高斯随机噪声，模拟真实传感器的自然波动。
/// 每台机器使用固定随机种子，保证相同配置下的可复现性。
/// </summary>
public class CavityPressureGenerator
{
    /// <summary>随机数生成器，使用固定种子保证可复现性（每台机器一个独立实例）</summary>
    private readonly Random _rng;

    /// <summary>
    /// 构造函数，初始化随机数生成器。
    /// </summary>
    /// <param name="seed">随机种子，相同种子产生完全一致的曲线序列。建议每台机器使用 MachineId.GetHashCode() 作为种子</param>
    public CavityPressureGenerator(int seed = 42)
    {
        _rng = new Random(seed);
    }

    /// <summary>
    /// 为指定型腔生成一个完整注塑周期的压力曲线（覆盖合模→注射→保压→冷却→开模→顶出→待机全过程）。
    /// 如果传感器故障（SensorDropout），则返回全零曲线，模拟信号丢失。
    /// 压力数组的采样率由 profile.SamplingRateHz 决定（通常 1000Hz），总点数 = TotalTimeMs × Hz / 1000。
    /// </summary>
    /// <param name="profile">压力曲线形状参数（峰值压力、保压压力、各阶段时间等）</param>
    /// <param name="cavityNumber">型腔编号（从 1 开始），用于查找流道平衡系数</param>
    /// <param name="fault">当前故障状态，决定压力曲线是否需要按故障模式变形</param>
    /// <returns>包含时间戳数组、压力数组和提取特征值的 SimulatedCavityCurve 对象</returns>
    public SimulatedCavityCurve Generate(CavityPressureProfile profile, int cavityNumber, FaultState fault)
    {
        // 传感器掉线故障：直接返回全零曲线，无需计算
        if (fault.SensorDropout)
            return GenerateDropoutCurve(profile, cavityNumber);

        // 第一步：构建本周期的阶段时间线（各阶段的起止时刻，单位 ms）
        var phases = InjectionCyclePhases.BuildPhases(
            profile.TotalTimeMs / 1000.0, profile.FillTimeS, profile.PackingTimeS, profile.CoolingTauS);

        // 第二步：计算总采样点数，分配时间戳和压力数组
        int n = (int)(profile.TotalTimeMs * profile.SamplingRateHz / 1000f);
        var timestamps = new float[n]; // 时间戳数组（ms）
        var pressures = new float[n];  // 压力数组（Bar）

        float dt = 1000f / profile.SamplingRateHz; // 相邻采样点间隔（ms）

        // 第三步：获取本型腔的流道平衡系数（离浇口越远，压力越低）
        float cavityFactor = GetCavityBalanceFactor(profile, cavityNumber);

        // 第四步：根据平衡系数和故障乘数计算有效压力参数
        float effectivePeak = profile.PeakPressureBar * cavityFactor * fault.PressureMultiplier;     // 有效峰值压力(Bar)
        float effectivePacking = profile.PackingPressureBar * cavityFactor * fault.PressureMultiplier; // 有效保压压力(Bar)
        float effectiveFillTime = profile.FillTimeS * fault.FillTimeMultiplier;                       // 有效充填时间(s)

        // 如果故障设置了峰值压力覆盖（如短射），强制使用指定比例的峰值
        if (fault.PeakPressureOverridePct > 0)
            effectivePeak = profile.PeakPressureBar * fault.PeakPressureOverridePct / 100f;

        // 第五步：从阶段列表中提取关键时间边界（ms）
        float injectStart = phases.First(p => p.Name == "Inject").StartMs;  // 注射开始时刻
        float injectEnd   = phases.First(p => p.Name == "Inject").EndMs;    // 注射结束时刻（=保压开始）
        float packEnd     = phases.First(p => p.Name == "Pack").EndMs;      // 保压结束时刻（=冷却开始）
        float coolEnd     = phases.First(p => p.Name == "Cool").EndMs;      // 冷却结束时刻
        float ejectStart  = phases.FirstOrDefault(p => p.Name == "Eject")?.StartMs ?? coolEnd; // 顶出开始时刻
        float ejectEnd    = phases.FirstOrDefault(p => p.Name == "Eject")?.EndMs ?? coolEnd;   // 顶出结束时刻

        // 峰值压力追踪变量（用于提取特征）
        float peakPressure = 0f;  // 当前已遇到的最大压力(Bar)
        int peakIdx = 0;          // 峰值发生时的采样点索引
        int gateIdx = 0;          // 浇口冻结时的采样点索引（保压后期 70% 处设置）

        // 第六步：逐点计算压力值
        for (int i = 0; i < n; i++)
        {
            float tMs = i * dt; // 当前采样时刻（ms，从周期开始算）
            timestamps[i] = tMs;

            float pressure;

            if (tMs < injectStart)
            {
                // ===== 合模阶段 =====
                // 模具正在关闭和锁紧，型腔内尚无熔体，压力为零
                pressure = 0f;
            }
            else if (tMs < injectEnd)
            {
                // ===== 注射充填阶段 =====
                // 使用 Sigmoid（S 形曲线）模拟熔体前锋充填型腔的过程：
                //   - 初期：熔体刚进入型腔，压力缓慢上升
                //   - 中期：熔体快速推进，压力急剧上升
                //   - 末期：型腔接近充满，压力趋于峰值（斜率减缓）
                // Sigmoid 公式：1 / (1 + exp(-12 × (x - 0.5)))，其中 x 是充填进度（0~1）
                float tInject = (tMs - injectStart) / 1000f; // 距注射开始的时间（秒）
                float fillProgress = tInject / effectiveFillTime; // 充填进度（0→1）
                float sigmoid = 1f / (1f + MathF.Exp(-12f * (fillProgress - 0.5f)));
                pressure = effectivePeak * sigmoid;

                // 叠加液压泵的高频小幅噪声（标准差 ≈ 峰值压力的 1.2%）
                pressure += (float)SampleGaussian() * effectivePeak * 0.012f;
            }
            else if (tMs < packEnd)
            {
                // ===== 保压阶段 =====
                // 充填完成（V/P 切换）后，螺杆从速度控制切换到压力控制：
                //   1. 前 10% 时间：压力从注射峰值平滑过渡到保压设定值（线性插值）
                //   2. 后续时间：保压压力缓慢衰减（最多衰减到 85%），模拟熔体逐渐固化
                float packProgress = (tMs - injectEnd) / (packEnd - injectEnd); // 保压进度（0→1）

                // 前 10% 做线性过渡（切换瞬间的压力突变会让螺杆背压缓慢降低）
                float transitionPct = Math.Clamp(packProgress / 0.1f, 0f, 1f);
                float holdPressure = effectivePeak + (effectivePacking - effectivePeak) * transitionPct;

                // 缓慢衰减因子（模拟熔体固化后体积收缩导致压力稍降）
                float decayFactor = 1f - 0.12f * (packProgress - 0.1f);
                pressure = holdPressure * Math.Clamp(decayFactor, 0.85f, 1.0f);

                // 叠加保压阶段的过程噪声（标准差 ≈ 保压压力的 0.8%，比充填阶段更平稳）
                pressure += (float)SampleGaussian() * effectivePacking * 0.008f;

                // 浇口冻结检测：保压后期（进度 > 70%）的第一个点设为浇口冻结时刻
                // 实际生产中浇口冻结意味着材料停止流入，此后不再有效补缩
                if (packProgress > 0.7f && gateIdx == 0)
                    gateIdx = i;
            }
            else if (tMs < coolEnd)
            {
                // ===== 冷却阶段 =====
                // 制品在模具中继续冷却固化，型腔压力指数衰减至接近零：
                //   P(t) = P_base × exp(-t_cool / τ)
                //   其中 P_base = 保压末尾压力 × 0.88（考虑过渡损耗），τ = 冷却时间常数
                float tCool = (tMs - packEnd) / 1000f; // 距保压结束的时间（秒）
                float decayBase = effectivePacking * 0.88f; // 冷却阶段初始压力（约为保压压力的 88%）
                pressure = decayBase * MathF.Exp(-tCool / profile.CoolingTauS);

                // 叠加低频小幅噪声（模拟模具"呼吸"—冷却收缩导致的微小压力波动）
                pressure += (float)SampleGaussian() * 1.5f;
            }
            else if (tMs >= ejectStart && tMs < ejectEnd)
            {
                // ===== 顶出阶段 =====
                // 顶出针推出制品时，会对模腔产生短暂的机械压力脉冲（约 15 Bar）
                // 使用半个正弦波模拟：从零开始推进，到达中点压力最大，然后回退至零
                float ejectProgress = (tMs - ejectStart) / (ejectEnd - ejectStart);
                float ejectPulse = 15f * MathF.Sin(MathF.PI * ejectProgress); // 峰值约 15 Bar 的顶出脉冲
                pressure = ejectPulse + (float)SampleGaussian() * 1f;
            }
            else
            {
                // ===== 开模/待机阶段 =====
                // 模具打开或螺杆预塑计量，型腔暴露大气，压力为零
                pressure = 0f;
            }

            // 叠加故障引起的额外噪声（如拉丝、银纹等导致压力信号不稳定）
            if (fault.AddNoiseFactor > 0 && pressure > 1f)
                pressure += (float)SampleGaussian() * pressure * fault.AddNoiseFactor;

            // 压力不能为负值（物理约束：型腔内绝对压力不低于大气压）
            pressure = Math.Max(pressure, 0f);
            pressures[i] = pressure;

            // 更新峰值压力追踪
            if (pressure > peakPressure)
            {
                peakPressure = pressure;
                peakIdx = i; // 记录峰值位置索引
            }
        }

        // 第七步：从压力数组中提取关键特征值
        float fillTimeMs = peakIdx * dt - injectStart; // 充填时间 = 从注射开始到峰值（ms）
        float auc = ComputeTrapezoidalIntegral(pressures, dt); // 总曲线面积（Bar·ms）
        float gateFreezingTimeMs = gateIdx > 0 ? gateIdx * dt : packEnd; // 浇口冻结时刻（ms）

        // 分段积分：计算充填段和保压段各自的面积
        int injectStartIdx = (int)(injectStart / dt);
        float fillAuc    = ComputePartialIntegral(pressures, injectStartIdx, peakIdx, dt);
        float packingAuc = ComputePartialIntegral(pressures, peakIdx, gateIdx > 0 ? gateIdx : (int)(packEnd / dt), dt);

        return new SimulatedCavityCurve
        {
            CavityNumber         = cavityNumber,
            TimestampsMs         = timestamps,
            PressureBar          = pressures,
            PeakPressureBar      = peakPressure,
            TimeToPeakMs         = fillTimeMs,
            AreaUnderCurveBarMs  = auc,
            FillTimeMs           = fillTimeMs,
            GateFreezingTimeMs   = gateFreezingTimeMs,
            FillPhaseAucBarMs    = fillAuc,
            PackingPhaseAucBarMs = packingAuc
        };
    }

    /// <summary>
    /// 基础版压力计算（仅覆盖充填→保压→冷却三段，不含合模/开模/顶出等机械动作阶段）。
    /// 此方法在旧版本中使用，新版已由 Generate() 内嵌的阶段时间线逻辑替代。
    /// 保留此方法是为了向后兼容，实际生成逻辑请看 Generate()。
    /// </summary>
    /// <param name="t">距充填开始的时间（秒）</param>
    /// <param name="fillTimeS">充填时间（秒）</param>
    /// <param name="peakPressure">峰值压力（巴）</param>
    /// <param name="packingPressure">保压压力（巴）</param>
    /// <param name="packingTimeS">保压时间（秒）</param>
    /// <param name="coolingTauS">冷却指数衰减时间常数（秒）</param>
    /// <param name="noiseFactor">额外噪声系数（0 = 无附加噪声）</param>
    /// <returns>该时刻的模腔压力（巴），最小值为 0</returns>
    private float ComputePressure(float t, float fillTimeS, float peakPressure, float packingPressure,
        float packingTimeS, float coolingTauS, float noiseFactor)
    {
        float pressure;

        if (t < fillTimeS)
        {
            // 充填阶段：Sigmoid S 形压力上升
            // 物理含义：模拟熔体前锋从浇口向末端推进，充满率越高压力越大
            float fillProgress = t / fillTimeS; // 充填进度（0→1）
            float sigmoid = 1f / (1f + MathF.Exp(-12f * (fillProgress - 0.5f)));
            pressure = peakPressure * sigmoid;

            // 液压泵噪声：高频小幅波动（标准差约为峰值的 1.2%）
            pressure += (float)SampleGaussian() * peakPressure * 0.012f;
        }
        else if (t < fillTimeS + packingTimeS)
        {
            // 保压阶段：先从峰值平滑切换到保压设定值，再缓慢衰减
            float packProgress = (t - fillTimeS) / packingTimeS; // 保压进度（0→1）

            // 前 10% 线性过渡：注射峰值 → 保压设定值
            float transitionPct = Math.Clamp(packProgress / 0.1f, 0f, 1f);
            float holdPressure = peakPressure + (packingPressure - peakPressure) * transitionPct;

            // 缓慢指数型衰减（聚合物在固化过程中对压力的抵抗力减弱）
            float decayFactor = 1f - 0.12f * (packProgress - 0.1f);
            pressure = holdPressure * Math.Clamp(decayFactor, 0.85f, 1.0f);

            // 过程控制噪声（标准差约为保压压力的 0.8%）
            pressure += (float)SampleGaussian() * packingPressure * 0.008f;
        }
        else
        {
            // 冷却阶段：指数衰减至零
            // 公式：P = P_base × exp(-t_cool / τ)，其中 P_base = 保压压力 × 88%
            float tCool = t - fillTimeS - packingTimeS; // 距保压结束的时间（秒）
            float decayBase = packingPressure * 0.88f;
            pressure = decayBase * MathF.Exp(-tCool / coolingTauS);
            pressure = Math.Max(pressure, 0f);

            // 低频噪声（模具热膨胀/收缩引起的微小压力波动，固定标准差 1.5 Bar）
            pressure += (float)SampleGaussian() * 1.5f;
            pressure = Math.Max(pressure, 0f);
        }

        // 故障引起的附加随机扰动
        if (noiseFactor > 0)
            pressure += (float)SampleGaussian() * pressure * noiseFactor;

        return Math.Max(pressure, 0f);
    }

    /// <summary>
    /// 获取指定型腔的流道平衡系数。
    /// 多腔模具中，因流道长度不同，各型腔的充填压力存在差异：
    ///   - 离浇口最近的型腔（腔 1）压力最高，系数 = 1.0
    ///   - 每增加一个腔号，压力降低约 1.5%（受流道摩擦损耗影响）
    /// 如果配置文件中提供了自定义系数，则直接使用配置值（支持非对称流道）。
    /// </summary>
    /// <param name="profile">包含 CavityBalanceFactors 数组的压力配置</param>
    /// <param name="cavityNumber">型腔编号（从 1 开始）</param>
    /// <returns>该型腔的平衡系数（0.0 ~ 1.0），乘以标称压力得到该腔实际压力</returns>
    private static float GetCavityBalanceFactor(CavityPressureProfile profile, int cavityNumber)
    {
        // 优先使用配置文件中指定的精确平衡系数
        if (profile.CavityBalanceFactors.Length >= cavityNumber)
            return profile.CavityBalanceFactors[cavityNumber - 1];

        // 默认规则：腔号越大，压力越低（每腔递减 1.5%）
        // 例如：腔1 = 1.000，腔2 = 0.985，腔3 = 0.970，腔4 = 0.955
        return 1.0f - (cavityNumber - 1) * 0.015f;
    }

    /// <summary>
    /// 使用梯形法则计算整条压力曲线的面积（曲线下积分）。
    /// 梯形法则：相邻两点之间的面积 ≈ (P[i] + P[i-1]) / 2 × Δt
    /// 这是工业传感器系统（如 Kistler CoMo）计算"面积（AUC）"特征的标准方法。
    /// AUC 与制品质量高度相关——AUC 越大，注入的能量越多，通常制品越重。
    /// </summary>
    /// <param name="values">压力采样数组（巴）</param>
    /// <param name="dt">相邻采样点的时间间隔（毫秒）</param>
    /// <returns>曲线面积（巴·毫秒，Bar·ms）</returns>
    private static float ComputeTrapezoidalIntegral(float[] values, float dt)
    {
        float sum = 0f;
        for (int i = 1; i < values.Length; i++)
            sum += (values[i] + values[i - 1]) * 0.5f * dt; // 梯形面积 = 上底+下底)/2 × 高
        return sum;
    }

    /// <summary>
    /// 使用梯形法则计算压力曲线指定区间的面积（分段积分）。
    /// 用于计算充填阶段（注射开始→峰值）和保压阶段（峰值→浇口冻结）的局部面积，
    /// 比总面积更能反映各阶段独立的工艺状态变化。
    /// </summary>
    /// <param name="values">压力采样数组（巴）</param>
    /// <param name="startIdx">积分起始点索引（含）</param>
    /// <param name="endIdx">积分终止点索引（含）</param>
    /// <param name="dt">相邻采样点的时间间隔（毫秒）</param>
    /// <returns>指定区间的曲线面积（巴·毫秒，Bar·ms），区间无效时返回 0</returns>
    private static float ComputePartialIntegral(float[] values, int startIdx, int endIdx, float dt)
    {
        // 边界保护：防止索引越界
        startIdx = Math.Max(0, startIdx);
        endIdx   = Math.Min(values.Length - 1, endIdx);
        if (endIdx <= startIdx) return 0f; // 无效区间返回零

        float sum = 0f;
        for (int i = startIdx + 1; i <= endIdx; i++)
            sum += (values[i] + values[i - 1]) * 0.5f * dt;
        return sum;
    }

    /// <summary>
    /// 生成传感器掉线时的全零压力曲线。
    /// 当 FaultState.SensorDropout = true 时调用，返回时间戳正常但压力全为零的曲线。
    /// 这模拟了传感器电缆断路、接头松动或信号调理器故障等硬件故障场景。
    /// 全零曲线会被边缘代理识别为"传感器异常"，触发硬件维护警报。
    /// </summary>
    /// <param name="profile">压力配置（用于确定采样点数和时间戳）</param>
    /// <param name="cavityNumber">型腔编号</param>
    /// <returns>压力全为零的虚假曲线（时间戳正常，压力均为 0）</returns>
    private SimulatedCavityCurve GenerateDropoutCurve(CavityPressureProfile profile, int cavityNumber)
    {
        int n = (int)(profile.TotalTimeMs * profile.SamplingRateHz / 1000f);
        float dt = 1000f / profile.SamplingRateHz; // 采样间隔（ms）
        return new SimulatedCavityCurve
        {
            CavityNumber  = cavityNumber,
            TimestampsMs  = Enumerable.Range(0, n).Select(i => i * dt).ToArray(), // 时间轴正常
            PressureBar   = new float[n], // 压力全为零（模拟信号丢失）
            PeakPressureBar = 0f          // 峰值为零，触发质量判废
        };
    }

    /// <summary>
    /// 使用 Box-Muller 变换采样标准正态分布随机数（均值=0，标准差=1）。
    /// 物理背景：注塑机的传感器噪声、液压波动、熔体流动不稳定性均近似服从正态分布，
    /// 因此使用高斯噪声比均匀噪声更真实地还原工业现场数据特征。
    /// Box-Muller 公式：Z = sqrt(-2 × ln(U1)) × sin(2π × U2)
    ///   其中 U1、U2 是 (0,1] 区间均匀分布随机数。
    /// </summary>
    /// <returns>服从 N(0,1) 分布的随机浮点数</returns>
    private double SampleGaussian()
    {
        // Box-Muller 变换：将两个均匀分布随机数转换为正态分布
        double u1 = 1.0 - _rng.NextDouble(); // 避免 log(0)，使用 1-U 确保 > 0
        double u2 = 1.0 - _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
