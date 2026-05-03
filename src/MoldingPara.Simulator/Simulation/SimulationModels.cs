namespace MoldingPara.Simulator.Simulation;

/// <summary>
/// 模腔压力曲线的形状参数模型。
/// 描述一次注塑充填过程中压力曲线的物理特征：峰值压力、保压压力、充填时间等。
/// 这些参数作为"蓝图"传给 CavityPressureGenerator 来生成实际的压力采样数组。
/// </summary>
public class CavityPressureProfile
{
    /// <summary>充填阶段结束时的峰值模腔压力（巴）。注射螺杆推进到V/P切换点时的最大压力</summary>
    public float PeakPressureBar { get; set; } = 800f; // 单位：巴(Bar)

    /// <summary>保压阶段的目标保持压力（巴）。充填完成后切换到保压，补偿材料收缩</summary>
    public float PackingPressureBar { get; set; } = 580f; // 单位：巴(Bar)

    /// <summary>充填时间（秒）。螺杆从注射开始到 V/P 切换点所用的时间</summary>
    public float FillTimeS { get; set; } = 0.8f; // 单位：秒(s)

    /// <summary>保压时间（秒）。保持保压压力以压实模腔并补偿收缩的持续时间</summary>
    public float PackingTimeS { get; set; } = 3.0f; // 单位：秒(s)

    /// <summary>
    /// 冷却阶段的指数衰减时间常数（秒）。
    /// 物理含义：τ 越大，压力下降越慢，表示材料冷却速率较慢或模温较高。
    /// 冷却阶段压力 ≈ P₀ × exp(-t/τ)
    /// </summary>
    public float CoolingTauS { get; set; } = 2.5f; // 单位：秒(s)，指数衰减时间常数τ

    /// <summary>
    /// 本次数据生成覆盖的总时长（毫秒）。
    /// 对应整个注塑周期时间（如 28500ms = 28.5s），包含合模、注射、保压、冷却、开模、顶出全部阶段。
    /// </summary>
    public float TotalTimeMs { get; set; } = 8000f; // 单位：毫秒(ms)

    /// <summary>压力传感器采样频率（赫兹）。1000Hz 表示每秒采集 1000 个数据点，可捕捉充填阶段的高频变化</summary>
    public float SamplingRateHz { get; set; } = 1000f; // 单位：赫兹(Hz)

    /// <summary>
    /// 各型腔的流道平衡系数数组（0.0 ~ 1.0）。
    /// 多腔模具中，离浇口较远的型腔压力通常略低。
    /// 例如 4 腔：[1.0, 0.985, 0.970, 0.955]，腔号越大压力越低。
    /// 若数组为空则使用默认值（每腔递减 1.5%）。
    /// </summary>
    public float[] CavityBalanceFactors { get; set; } = Array.Empty<float>();
}

/// <summary>
/// 注塑机工艺参数设定值/实际值模型。
/// 既用于存储机器的目标设定值（Setpoints），也用于存储带有随机噪声的实际检测值（Actuals）。
/// 包含注射、保压、冷却、温度、螺杆等全部关键工艺参数。
/// </summary>
public class MachineSetpoints
{
    /// <summary>注射速度（毫米/秒）。螺杆向前推进的线速度，影响充填速率和剪切热</summary>
    public double InjectionSpeedMmS { get; set; } = 80.0; // 单位：毫米/秒(mm/s)

    /// <summary>注射压力（巴）。液压缸施加在螺杆上的压力，驱动熔体充填模腔</summary>
    public double InjectionPressureBar { get; set; } = 850.0; // 单位：巴(Bar)

    /// <summary>保压压力（巴）。充填完成后切换的维持压力，补偿熔体冷却收缩</summary>
    public double PackingPressureBar { get; set; } = 600.0; // 单位：巴(Bar)

    /// <summary>保压时间（秒）。保持保压压力的持续时长，过长会增加制品内应力</summary>
    public double PackingTimeS { get; set; } = 3.0; // 单位：秒(s)

    /// <summary>冷却时间（秒）。螺杆开始预塑到开模的等待时间，确保制品充分固化</summary>
    public double CoolingTimeS { get; set; } = 12.0; // 单位：秒(s)

    /// <summary>背压（巴）。螺杆预塑（退回）时施加的阻力，影响熔体均匀性和塑化质量</summary>
    public double BackPressureBar { get; set; } = 80.0; // 单位：巴(Bar)

    /// <summary>螺杆转速（转/分钟）。预塑阶段螺杆旋转速度，影响剪切热和塑化效率</summary>
    public double ScrewSpeedRpm { get; set; } = 120.0; // 单位：转/分钟(rpm)

    /// <summary>
    /// 料筒各段温度（摄氏度）数组，从料斗端到喷嘴端共 5 段。
    /// 温度通常从后段到前段逐渐升高，例如 ABS：[220, 230, 235, 240, 245]°C。
    /// </summary>
    public double[] BarrelTempsDegC { get; set; } = { 220, 230, 240, 245, 248 }; // 单位：摄氏度(°C)，共5段

    /// <summary>喷嘴温度（摄氏度）。熔体最后一个加热控制点，直接影响进入模具的熔体温度</summary>
    public double NozzleTempDegC { get; set; } = 248.0; // 单位：摄氏度(°C)

    /// <summary>定模侧（固定模板）模具温度（摄氏度）。由冷却水控制</summary>
    public double MoldTempFixedDegC { get; set; } = 60.0; // 单位：摄氏度(°C)

    /// <summary>动模侧（移动模板）模具温度（摄氏度）。由冷却水控制</summary>
    public double MoldTempMovingDegC { get; set; } = 60.0; // 单位：摄氏度(°C)

    /// <summary>V/P 切换位置（毫米）。螺杆从速度控制切换到压力控制时的螺杆位置，影响充填量</summary>
    public double SwitchoverPositionMm { get; set; } = 8.5; // 单位：毫米(mm)

    /// <summary>
    /// 缓冲垫量（毫米）。注射完成后螺杆前端剩余熔体的厚度。
    /// 过小（&lt;2mm）说明计量不足，过大说明计量过多；正常范围约 5~10mm。
    /// </summary>
    public double CushionMm { get; set; } = 5.5; // 单位：毫米(mm)

    /// <summary>
    /// 注射量（克）。每模次实际注入模腔的熔体重量。
    /// 该值由缓冲垫量和材料密度共同决定，是评估制品重量一致性的关键指标。
    /// </summary>
    public double ShotWeightG { get; set; } = 45.2; // 单位：克(g)
}

/// <summary>
/// 工艺参数漂移状态追踪器。
/// 记录机器长期运行中各参数偏离基准值的累积量。
/// 漂移模拟真实世界中螺杆磨损、模具老化、冷却水温变化等缓慢劣化现象。
/// 随着模次增加，漂移量逐渐累积，最终可能触发超出控制限的报警。
/// </summary>
public class DriftState
{
    /// <summary>
    /// 缓冲垫量的累积漂移（毫米）。
    /// 正值表示垫量增大（螺杆磨损导致计量位置偏移），负值表示减小。
    /// </summary>
    public double CushionDriftMm { get; set; } = 0; // 单位：毫米(mm)

    /// <summary>
    /// 压力参数的累积漂移（百分比）。
    /// 例如 +2.0 表示实际压力比设定值高 2%，反映液压系统轻微异常。
    /// </summary>
    public double PressureDriftPct { get; set; } = 0; // 单位：百分比(%)

    /// <summary>
    /// 温度的累积漂移（摄氏度）。
    /// 反映加热圈老化或冷却水温季节性变化导致的温度偏移。
    /// </summary>
    public double TempDriftDegC { get; set; } = 0; // 单位：摄氏度(°C)

    /// <summary>
    /// 周期时间的累积漂移（秒）。
    /// 正值表示周期变长（如螺杆预塑时间延长），通常与温度和材料有关。
    /// </summary>
    public double CycleTimeDriftS { get; set; } = 0; // 单位：秒(s)

    /// <summary>当前已完成的总模次数，用于计算漂移随时间的变化规律</summary>
    public int ShotCount { get; set; } = 0; // 单位：模次
}

/// <summary>
/// 当前活跃的故障状态。
/// 描述某次故障对压力曲线形状的影响方式，通过乘数和覆盖值改变压力生成逻辑。
/// 例如"短射"故障：PressureMultiplier=0.6（压力只达到正常的60%），FillTimeMultiplier=1.5（充填更慢）。
/// </summary>
public class FaultState
{
    /// <summary>当前故障场景名称，例如 "ShortShot"、"Flash"、"None"（无故障）</summary>
    public string Scenario { get; set; } = "None";

    /// <summary>故障是否处于活跃状态。false 表示正常生产，true 表示当前模次存在故障</summary>
    public bool IsActive { get; set; } = false;

    /// <summary>
    /// 压力曲线整体缩放系数（乘数）。
    /// 1.0 = 正常；0.6 = 压力只有正常的 60%（短射）；1.35 = 压力超出 35%（飞边）。
    /// </summary>
    public float PressureMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// 充填时间的缩放系数（乘数）。
    /// 1.0 = 正常；1.5 = 充填时间延长 50%（熔体流动受阻）；0.75 = 充填更快（分型面开裂）。
    /// </summary>
    public float FillTimeMultiplier { get; set; } = 1.0f;

    /// <summary>
    /// 峰值压力覆盖百分比（0 = 不覆盖，使用正常计算值）。
    /// 例如 35 表示峰值压力强制设为正常峰值的 35%，用于模拟严重短射时的极低压力。
    /// </summary>
    public float PeakPressureOverridePct { get; set; } = 0f; // 0=no override（0表示不覆盖）

    /// <summary>
    /// 附加噪声系数（0 = 不加噪声）。
    /// 该系数乘以当前压力后作为额外随机噪声叠加，用于模拟拉丝、银纹等导致压力抖动的故障。
    /// </summary>
    public float AddNoiseFactor { get; set; } = 0f;

    /// <summary>
    /// 传感器是否掉线（true = 传感器故障，返回全零压力曲线）。
    /// 模拟传感器电缆断路、接头松动等导致信号丢失的硬件故障。
    /// </summary>
    public bool SensorDropout { get; set; } = false;
}

/// <summary>
/// 一个完整注塑模次的全部模拟数据汇总。
/// 包含该模次的时间信息、机器实际参数、所有型腔的压力曲线，以及故障和质量判定结果。
/// 这个类的实例会被序列化为 JSON 并通过 MQTT 发布到 cycle/completed 主题。
/// </summary>
public class SimulatedCycleData
{
    /// <summary>所属机器的唯一标识符，例如 "IMM-001"</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>本模次的唯一 ID（基于 Unix 时间戳 + 模次编号生成），用于追溯和去重</summary>
    public long CycleId { get; set; }

    /// <summary>本模次的顺序编号（从 1 开始累加），每次机器重启归零</summary>
    public int CycleNumber { get; set; }

    /// <summary>本模次开始时间（UTC）</summary>
    public DateTimeOffset StartTime { get; set; }

    /// <summary>本模次结束时间（UTC）</summary>
    public DateTimeOffset EndTime { get; set; }

    /// <summary>实际周期时间（秒），等于 EndTime - StartTime，包含漂移偏差</summary>
    public double CycleTimeS { get; set; } // 单位：秒(s)

    /// <summary>本模次机器各项工艺参数的实际值（含随机噪声和漂移偏差，非设定值）</summary>
    public MachineSetpoints Actuals { get; set; } = new();

    /// <summary>各型腔的压力曲线列表，每个型腔对应一条曲线，包含时间戳数组和压力数组</summary>
    public List<SimulatedCavityCurve> CavityCurves { get; set; } = new();

    /// <summary>本模次触发的故障场景名称，"None" 表示正常，其他值表示具体故障类型</summary>
    public string FaultScenario { get; set; } = "None";
}

/// <summary>
/// 单个型腔单个传感器的压力曲线数据及提取的特征指标。
/// 每条曲线包含完整的时间-压力采样序列，以及由曲线计算出的关键特征值。
/// 这些特征值是质量评估的核心输入，对应工业实践中 Kistler CoMo 系统的输出指标。
///
/// 多传感器支持：每个型腔可安装多个压力传感器（如近浇口、远浇口），
/// 通过 SensorPosition 和 SensorIndex 字段区分不同传感器的数据。
/// </summary>
public class SimulatedCavityCurve
{
    /// <summary>型腔编号（从 1 开始）。多腔模具中区分各型腔</summary>
    public int CavityNumber { get; set; }

    /// <summary>
    /// 传感器位置标识，描述该传感器在型腔中的安装位置。
    /// 常见位置：
    ///   "NearGate"  — 近浇口（靠近注入口，压力最先到达且最高）
    ///   "FarGate"   — 远浇口（远离注入口，压力最后到达且较低）
    ///   "Center"    — 型腔中部
    ///   "Runner"    — 流道中
    /// </summary>
    public string SensorPosition { get; set; } = "NearGate";

    /// <summary>传感器在型腔内的序号（从 1 开始），区分同一型腔内的多个传感器</summary>
    public int SensorIndex { get; set; } = 1;

    /// <summary>时间戳数组（毫秒），从周期开始到结束，与 PressureBar 数组一一对应</summary>
    public float[] TimestampsMs { get; set; } = Array.Empty<float>(); // 单位：毫秒(ms)

    /// <summary>压力采样数组（巴），与 TimestampsMs 数组对应，表示每个时刻的模腔压力</summary>
    public float[] PressureBar { get; set; } = Array.Empty<float>(); // 单位：巴(Bar)

    /// <summary>整条曲线中的最大峰值压力（巴），发生在充填阶段结束时</summary>
    public float PeakPressureBar { get; set; } // 单位：巴(Bar)

    /// <summary>从注射开始到峰值压力出现的时间（毫秒），反映充填速率</summary>
    public float TimeToPeakMs { get; set; } // 单位：毫秒(ms)

    /// <summary>整条压力曲线的曲线面积（Bar·ms），反映总体注射能量，是最常用的质量相关特征</summary>
    public float AreaUnderCurveBarMs { get; set; } // 单位：巴·毫秒(Bar·ms)

    /// <summary>充填时间（毫秒）。从注射开始到峰值压力（V/P 切换）的持续时间</summary>
    public float FillTimeMs { get; set; } // 单位：毫秒(ms)

    /// <summary>
    /// 浇口冻结时间（毫秒）。保压阶段后期，浇口处熔体固化的时间点。
    /// 浇口冻结后，即使继续施加保压也无法再向型腔补料，因此它决定了最终的制品重量。
    /// </summary>
    public float GateFreezingTimeMs { get; set; } // 单位：毫秒(ms)

    /// <summary>
    /// 充填阶段曲线面积（Bar·ms）。积分范围：从注射开始到峰值压力点（0 → peak）。
    /// 对应 Kistler CoMo 的分相段积分，用于精细化质量判定，比总面积更灵敏。
    /// </summary>
    public float FillPhaseAucBarMs { get; set; }    // 充填段积分（注射开始→峰值），单位：巴·毫秒(Bar·ms)

    /// <summary>
    /// 保压阶段曲线面积（Bar·ms）。积分范围：从峰值压力到浇口冻结点（peak → gate freeze）。
    /// 反映保压补料量，与制品重量高度相关；过低可能导致缩痕，过高可能导致过保压。
    /// </summary>
    public float PackingPhaseAucBarMs { get; set; } // 保压段积分（峰值→浇口冻结），单位：巴·毫秒(Bar·ms)
}

/// <summary>
/// 注塑周期单个工艺阶段的时间区间定义。
/// 描述某个阶段（如"合模"、"注射"、"保压"）在整个周期时间轴上的起止位置。
/// 用于压力曲线生成时确定各阶段的时间边界，以及实时流式传输时标注当前所处阶段。
/// </summary>
public class CyclePhaseDefinition
{
    /// <summary>阶段名称，例如 "MoldClose"（合模）、"Inject"（注射）、"Pack"（保压）、"Cool"（冷却）、"MoldOpen"（开模）、"Eject"（顶出）、"Idle"（待机）</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>本阶段在周期时间轴上的开始时刻（毫秒），从周期 t=0 算起</summary>
    public float StartMs { get; set; } // 单位：毫秒(ms)

    /// <summary>本阶段在周期时间轴上的结束时刻（毫秒）</summary>
    public float EndMs { get; set; } // 单位：毫秒(ms)

    /// <summary>本阶段的持续时长（毫秒），由 EndMs - StartMs 自动计算</summary>
    public float DurationMs => EndMs - StartMs; // 单位：毫秒(ms)
}

/// <summary>
/// 注塑周期各阶段时间轴构建工具类（静态工具类，不需要实例化）。
/// 根据总周期时间和关键工艺参数，按照真实注塑机的时序比例分配各阶段时间。
/// 生成的阶段列表用于：
///   1. 压力曲线生成——确定各阶段的压力计算逻辑边界
///   2. 实时数据流——为每个数据块标注当前所处的工艺阶段名称
/// </summary>
public static class InjectionCyclePhases
{
    /// <summary>
    /// 根据周期总时间和工艺参数，构建完整的注塑周期阶段时间线。
    /// 各阶段时间按工业典型比例分配（以 28.5s ABS 周期为基准）：
    ///   合模（~7%）→ 注射充填（fill时间）→ 保压（pack时间）→ 冷却（~42%）→ 开模（~6%）→ 顶出（~4%）→ 待机（剩余时间）
    /// </summary>
    /// <param name="cycleTimeS">完整注塑周期的总时间（秒）</param>
    /// <param name="fillTimeS">充填时间（秒），螺杆注射推进阶段的持续时间</param>
    /// <param name="packingTimeS">保压时间（秒），维持保压压力的持续时间</param>
    /// <param name="coolingTauS">冷却时间常数（秒），用于指数衰减计算（注意：此处按总周期的 42% 分配冷却段，不直接使用 tau）</param>
    /// <returns>按时间顺序排列的各阶段定义列表，每个阶段含名称和起止时间</returns>
    public static List<CyclePhaseDefinition> BuildPhases(double cycleTimeS, float fillTimeS, float packingTimeS, float coolingTauS)
    {
        float totalMs = (float)(cycleTimeS * 1000); // 总周期时间换算为毫秒

        // 各阶段时间按实际注塑机典型比例分配
        float moldCloseMs = totalMs * 0.07f;              // 合模+锁模建压，约占总周期 7%（~2s）
        float fillMs = fillTimeS * 1000f;                  // 注射充填，固定时间（~800ms）
        float packMs = packingTimeS * 1000f;               // 保压/补料，固定时间（~3500ms）
        float coolMs = totalMs * 0.42f;                    // 冷却等待，约占总周期 42%（~12s）
        float moldOpenMs = totalMs * 0.06f;                // 开模行程，约占总周期 6%（~1.7s）
        float ejectMs = totalMs * 0.04f;                   // 顶出动作，约占总周期 4%（~1.1s）
        // 剩余时间 = 螺杆预塑（回退计量）+ 待机

        // 依次叠加每个阶段，构建完整的时间线
        float t = 0; // 当前时间指针（毫秒），从 0 开始累加
        var phases = new List<CyclePhaseDefinition>();

        // 阶段1：合模
        phases.Add(new CyclePhaseDefinition { Name = "MoldClose", StartMs = t, EndMs = t + moldCloseMs });
        t += moldCloseMs;

        // 阶段2：注射充填（sigmoid 压力上升）
        phases.Add(new CyclePhaseDefinition { Name = "Inject", StartMs = t, EndMs = t + fillMs });
        t += fillMs;

        // 阶段3：保压（压力维持+缓慢衰减）
        phases.Add(new CyclePhaseDefinition { Name = "Pack", StartMs = t, EndMs = t + packMs });
        t += packMs;

        // 阶段4：冷却（指数衰减至接近零压）
        phases.Add(new CyclePhaseDefinition { Name = "Cool", StartMs = t, EndMs = t + coolMs });
        t += coolMs;

        // 阶段5：开模
        phases.Add(new CyclePhaseDefinition { Name = "MoldOpen", StartMs = t, EndMs = t + moldOpenMs });
        t += moldOpenMs;

        // 阶段6：顶出（会产生短暂的顶出针压力脉冲）
        phases.Add(new CyclePhaseDefinition { Name = "Eject", StartMs = t, EndMs = t + ejectMs });
        t += ejectMs;

        // 阶段7：待机/预塑（螺杆回退计量，压力为零）
        float remaining = totalMs - t;
        if (remaining > 0)
            phases.Add(new CyclePhaseDefinition { Name = "Idle", StartMs = t, EndMs = totalMs });

        return phases;
    }
}
