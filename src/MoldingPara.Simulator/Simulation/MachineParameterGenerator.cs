namespace MoldingPara.Simulator.Simulation;

/// <summary>
/// 注塑机工艺参数生成器。
/// 负责在每个模次生成"实际值"——即在基准设定值（Setpoints）的基础上，
/// 叠加以下三类变化后得到的、模拟真实机器传感器输出的数据：
///
///   1. 模次间随机噪声（Shot-to-shot Gaussian Noise）：
///      每个参数都有约 ±0.5% 的高斯随机波动，这是正常注塑过程的固有变异，
///      源于液压油温度变化、螺杆摩擦热波动、材料批次差异等因素。
///
///   2. 长期漂移（Drift）：
///      随模次累积，部分参数缓慢偏离设定值，模拟机器老化，
///      例如螺杆磨损导致缓冲垫量增大、加热圈老化导致温度轻微偏移。
///
///   3. 故障效应（Fault Effects）：
///      当故障激活时，特定参数发生显著偏差，模拟各类工艺异常对参数的影响，
///      例如短射时注射压力和保压压力大幅下降，飞边时压力显著超高。
///
/// 每台机器实例独立，使用不同随机种子，确保多台机器数据互不相同。
/// </summary>
public class MachineParameterGenerator
{
    /// <summary>随机数生成器（用于高斯噪声采样），使用固定种子保证可复现</summary>
    private readonly Random _rng;

    /// <summary>
    /// 构造函数。
    /// </summary>
    /// <param name="seed">随机种子，建议每台机器使用不同值（如 MachineId.GetHashCode() + 1）</param>
    public MachineParameterGenerator(int seed = 123)
    {
        _rng = new Random(seed);
    }

    /// <summary>
    /// 生成本模次的实际工艺参数（含噪声、漂移和故障影响）。
    /// 处理流程：
    ///   1. 获取材料的物理特性（温度噪声、每毫米垫量对应重量）
    ///   2. 对每个参数叠加高斯随机噪声（模拟传感器抖动和过程变异）
    ///   3. 对温度和缓冲垫量叠加漂移量（模拟长期老化）
    ///   4. 根据材料和垫量计算注射量（克）
    ///   5. 如果故障激活，按故障类型对特定参数施加偏差
    ///   6. 对所有参数做物理约束（不允许出现负值或极小值）
    /// </summary>
    /// <param name="setpoints">基准设定值（不含噪声的目标值）</param>
    /// <param name="drift">当前漂移状态（累积偏移量）</param>
    /// <param name="fault">当前故障状态（是否活跃，以及各类偏差系数）</param>
    /// <param name="material">材料类型（决定温度噪声幅度和重量-垫量关系）</param>
    /// <returns>含噪声、漂移和故障影响的实际工艺参数（MachineSetpoints 实例）</returns>
    public MachineSetpoints Generate(MachineSetpoints setpoints, DriftState drift, FaultState fault, string material)
    {
        var materialProps = GetMaterialProperties(material);

        double noiseScale = 0.005; // 基础噪声比例：0.5%（注射参数的典型模次间变异系数）

        // ===== 注射参数（含较大噪声，因液压系统响应有随机延迟）=====
        double injPressure = ApplyNoise(setpoints.InjectionPressureBar, noiseScale * 2); // 注射压力（Bar），噪声 ±1%
        double injSpeed    = ApplyNoise(setpoints.InjectionSpeedMmS, noiseScale);        // 注射速度（mm/s），噪声 ±0.5%

        // ===== 保压参数 =====
        double packPressure = ApplyNoise(setpoints.PackingPressureBar, noiseScale * 1.5); // 保压压力（Bar），噪声 ±0.75%
        double packTime     = ApplyNoise(setpoints.PackingTimeS, noiseScale * 0.5);       // 保压时间（s），噪声 ±0.25%

        // ===== 缓冲垫量（关键质量指标，较大波动来自螺杆磨损和材料变异）=====
        // 缓冲垫量 = 基准设定值 + 长期漂移 + 随机噪声（标准差 0.25mm）
        double cushion = setpoints.CushionMm + drift.CushionDriftMm + SampleGaussian() * 0.25;
        cushion = Math.Max(cushion, 0.5); // 最小 0.5mm（物理约束：不允许螺杆撞底）

        // ===== 冷却时间（通常很稳定，噪声最小）=====
        double coolingTime = ApplyNoise(setpoints.CoolingTimeS, noiseScale * 0.3); // 噪声 ±0.15%

        // ===== 料筒温度（受加热圈性能和漂移影响，含材料特定噪声标准差）=====
        // 每段温度 = 设定值 + 长期温度漂移 + 高斯噪声（标准差由材料决定）
        var barrelTemps = setpoints.BarrelTempsDegC
            .Select(t => t + drift.TempDriftDegC + SampleGaussian() * materialProps.TempNoiseStdDev)
            .ToArray(); // 单位：摄氏度(°C)

        // 喷嘴温度噪声稍大（1.5 倍），因为喷嘴热电偶更容易受熔体流动扰动
        double nozzleTemp = setpoints.NozzleTempDegC + drift.TempDriftDegC
                          + SampleGaussian() * materialProps.TempNoiseStdDev * 1.5; // 单位：°C

        // ===== 模具温度（由冷却水决定，受环境温度和水温影响，标准差 ±1.2°C）=====
        double moldTempFixed  = setpoints.MoldTempFixedDegC  + SampleGaussian() * 1.2; // 定模侧（°C）
        double moldTempMoving = setpoints.MoldTempMovingDegC + SampleGaussian() * 1.2; // 动模侧（°C）

        // ===== 螺杆参数（背压波动较大，因液压比例阀精度限制）=====
        double backPressure = ApplyNoise(setpoints.BackPressureBar, noiseScale * 3); // 背压（Bar），噪声 ±1.5%
        double screwSpeed   = ApplyNoise(setpoints.ScrewSpeedRpm, noiseScale);       // 螺杆转速（rpm），噪声 ±0.5%

        // ===== 注射量（由缓冲垫量推算）=====
        // 物理关系：垫量每增加 1mm，注射量约增加 materialProps.WeightPerMmG 克
        // 这是因为缓冲垫量反映了螺杆前端剩余熔体，垫量偏大说明计量偏多
        double shotWeight = setpoints.ShotWeightG
                          + (cushion - setpoints.CushionMm) * materialProps.WeightPerMmG;
        shotWeight = Math.Max(shotWeight + SampleGaussian() * 0.15, 1.0); // 最小 1g（物理约束）

        // ===== 故障效应（如果故障激活，对关键参数施加显著偏差）=====
        if (fault.IsActive)
        {
            (injPressure, packPressure, cushion, nozzleTemp) = ApplyFaultToParameters(
                fault, injPressure, packPressure, cushion, nozzleTemp, setpoints);
        }

        // ===== 返回含全部变化的实际参数（并做物理约束防止负值）=====
        return new MachineSetpoints
        {
            InjectionSpeedMmS    = Math.Max(injSpeed, 1),       // 注射速度（mm/s），最小 1
            InjectionPressureBar = Math.Max(injPressure, 1),    // 注射压力（Bar），最小 1
            PackingPressureBar   = Math.Max(packPressure, 1),   // 保压压力（Bar），最小 1
            PackingTimeS         = Math.Max(packTime, 0.1),     // 保压时间（s），最小 0.1
            CoolingTimeS         = Math.Max(coolingTime, 1),    // 冷却时间（s），最小 1
            BackPressureBar      = Math.Max(backPressure, 5),   // 背压（Bar），最小 5
            ScrewSpeedRpm        = Math.Max(screwSpeed, 1),     // 螺杆转速（rpm），最小 1
            BarrelTempsDegC      = barrelTemps,                  // 料筒温度数组（°C）
            NozzleTempDegC       = nozzleTemp,                   // 喷嘴温度（°C）
            MoldTempFixedDegC    = moldTempFixed,                // 定模温度（°C）
            MoldTempMovingDegC   = moldTempMoving,               // 动模温度（°C）
            SwitchoverPositionMm = setpoints.SwitchoverPositionMm + SampleGaussian() * 0.1, // V/P 切换位置（mm），±0.1mm 噪声
            CushionMm            = cushion,                      // 缓冲垫量（mm）
            ShotWeightG          = shotWeight                    // 注射量（g）
        };
    }

    /// <summary>
    /// 根据故障场景对工艺参数施加特定偏差。
    /// 每种故障对参数的影响是根据实际注塑工艺分析确定的：
    ///   短射（ShortShot）：注射压力和保压压力大幅不足，垫量过大（螺杆没有充分推进）
    ///   飞边（Flash）：注射压力和保压压力超高，垫量极小（螺杆过度推进，材料溢出分型面）
    ///   缩痕（SinkMark）：保压不足（保压压力低，材料收缩未得到充分补偿）
    ///   翘曲（Warpage）：喷嘴温度过高（熔体过热，冷却不均匀导致内应力翘曲）
    ///   冷模（ColdMold）：需要更高注射和保压压力来补偿模温过低
    ///   过保压（OverPacking）：注射和保压压力超高，垫量极小（过度充填）
    /// </summary>
    /// <param name="fault">当前故障状态（含场景名称）</param>
    /// <param name="injP">当前注射压力（Bar，施加噪声后的值）</param>
    /// <param name="packP">当前保压压力（Bar，施加噪声后的值）</param>
    /// <param name="cushion">当前缓冲垫量（mm，施加噪声和漂移后的值）</param>
    /// <param name="nozzle">当前喷嘴温度（°C，施加噪声和漂移后的值）</param>
    /// <param name="setpoints">基准设定值（用于参考，未直接修改）</param>
    /// <returns>施加故障偏差后的（注射压力、保压压力、缓冲垫量、喷嘴温度）元组</returns>
    private (double injP, double packP, double cushion, double nozzle) ApplyFaultToParameters(
        FaultState fault, double injP, double packP, double cushion, double nozzle, MachineSetpoints setpoints)
    {
        return fault.Scenario switch
        {
            // 短射：注射和保压压力只有 75%/70%，垫量增加 80%（螺杆没有充分推进）
            "ShortShot"   => (injP * 0.75, packP * 0.70, cushion * 1.8, nozzle),
            // 飞边：注射和保压压力超高 25%/30%，垫量只剩 40%（螺杆过度推进，材料溢出）
            "Flash"       => (injP * 1.25, packP * 1.30, cushion * 0.4, nozzle),
            // 缩痕：保压不足（只有 60%），垫量增加 50%（填充不完全，材料收缩形成凹坑）
            "SinkMark"    => (injP, packP * 0.60, cushion * 1.5, nozzle),
            // 翘曲：喷嘴温度偏高 +15°C（熔体过热，不同位置冷却速率差异大导致翘曲）
            "Warpage"     => (injP, packP, cushion, nozzle + 15),
            // 冷模：注射和保压压力增加 10%（模温过低，需要更大压力推动高黏度熔体）
            "ColdMold"    => (injP * 1.1, packP * 1.1, cushion, nozzle),
            // 过保压：注射和保压压力超高 15%/40%，垫量只剩 30%（充填过度，零件超重有内应力）
            "OverPacking" => (injP * 1.15, packP * 1.4, cushion * 0.3, nozzle),
            // 其他故障：参数不变（仅通过压力曲线形状体现，参数层面无显著异常）
            _ => (injP, packP, cushion, nozzle)
        };
    }

    /// <summary>
    /// 材料物理特性记录（内部使用）。
    /// TempNoiseStdDev：该材料加工时料筒温度的典型模次间噪声标准差（°C）。
    ///   - 高流动性材料（PP/POM）噪声较小，高黏度材料（PC/PA66）噪声较大。
    /// WeightPerMmG：每毫米缓冲垫量对应的注射量变化（克/毫米）。
    ///   - 高密度材料（POM = 1.41 g/cm³）每毫米变化更重，低密度材料（PP = 0.90 g/cm³）较轻。
    /// </summary>
    private record MaterialProperties(
        double TempNoiseStdDev, // 温度噪声标准差（°C）
        double WeightPerMmG     // 垫量-重量换算系数（g/mm）
    );

    /// <summary>
    /// 根据材料类型返回对应的物理特性参数。
    /// 这些数值基于实际注塑工艺经验设定，用于生成更真实的模拟数据。
    /// </summary>
    /// <param name="material">材料类型字符串（不区分大小写）</param>
    /// <returns>对应材料的物理特性记录</returns>
    private static MaterialProperties GetMaterialProperties(string material) => material.ToUpper() switch
    {
        "PP"   => new MaterialProperties(1.0, 2.8),  // 聚丙烯：温度稳定，密度低（轻）
        "PA66" => new MaterialProperties(1.5, 3.2),  // 尼龙66：吸湿性强，温度波动较大
        "PC"   => new MaterialProperties(2.0, 3.5),  // 聚碳酸酯：高黏度，温度敏感性高
        "POM"  => new MaterialProperties(0.8, 3.8),  // 聚甲醛：结晶性强，温度精确稳定，密度高（重）
        "ABS"  => new MaterialProperties(1.2, 3.0),  // ABS：通用工程材料，中等噪声
        _      => new MaterialProperties(1.2, 3.0)   // 默认按 ABS 处理
    };

    /// <summary>
    /// 给参数值叠加高斯随机噪声。
    /// 公式：结果 = 原值 + 正态随机数 × 原值 × 噪声比例
    /// 这是"相对噪声"：噪声幅度与参数本身成比例，模拟传感器的百分比误差特性。
    /// 例如：注射压力 850 Bar，噪声比例 0.01 → 噪声标准差 = 8.5 Bar（约 ±8.5 Bar）
    /// </summary>
    /// <param name="value">基准值</param>
    /// <param name="noiseScale">噪声比例（0.005 = 0.5%，0.01 = 1%）</param>
    /// <returns>叠加高斯噪声后的参数值</returns>
    private double ApplyNoise(double value, double noiseScale)
        => value + SampleGaussian() * value * noiseScale;

    /// <summary>
    /// 使用 Box-Muller 变换采样标准正态分布随机数（均值=0，标准差=1）。
    /// 参见 CavityPressureGenerator.SampleGaussian() 中的详细原理说明。
    /// </summary>
    /// <returns>服从 N(0,1) 分布的随机浮点数</returns>
    private double SampleGaussian()
    {
        // 避免 log(0)：用 1-U 确保 U1 和 U2 严格大于 0
        double u1 = 1.0 - _rng.NextDouble();
        double u2 = 1.0 - _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
    }
}
