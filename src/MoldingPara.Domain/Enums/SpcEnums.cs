namespace MoldingPara.Domain.Enums;

/// <summary>
/// SPC控制图类型枚举。
/// 不同类型的控制图适用于不同的数据结构和过程特性，
/// 注塑单件连续生产最常用 ImR（个体-移动极差）图。
/// </summary>
public enum ControlChartType
{
    /// <summary>均值图（X-bar Chart）：用于子组样本（n≥2），绘制子组均值，与R图或S图配合使用。</summary>
    XBar = 0,

    /// <summary>极差图（R Chart）：与X-bar图配合，监控子组内的变异（数据离散程度）。</summary>
    R = 1,

    /// <summary>标准差图（S Chart）：子组较大（n≥10）时替代R图，比R图对异常值更敏感。</summary>
    S = 2,

    /// <summary>
    /// 个体-移动极差图（ImR / I-MR Chart）：适用于每次只有一个测量值的连续生产场景。
    /// 注塑机每模出一个数据点，是本系统的默认图型。
    /// I图监控单值，MR图监控相邻两点的差值（移动极差）。
    /// </summary>
    ImR = 3,

    /// <summary>
    /// 累积和图（CUSUM Chart）：对均值的小幅持续漂移非常敏感，能更早发现趋势变化，
    /// 常与ImR图互补使用以提高早期漂移检测能力。
    /// </summary>
    Cusum = 4,

    /// <summary>
    /// 指数加权移动平均图（EWMA Chart）：对每个新数据点赋予指数衰减权重，
    /// 平衡历史数据与当前观测，λ=0.2时对0.5~1.5σ的小偏移检测效果最佳。
    /// </summary>
    Ewma = 5
}

/// <summary>
/// SPC威斯康辛电气规则（Western Electric Rules）违规类型枚举。
/// 这8条规则是工业SPC的标准判异准则，任何一条被触发都意味着过程可能不受控，
/// 需要工程师介入分析根本原因。
/// </summary>
public enum SpcRuleViolation
{
    /// <summary>
    /// 规则1：单点超出控制限（超过±3σ）。
    /// 最基本的报警：一个点落在UCL以上或LCL以下，
    /// 表明过程发生了突发性异常变化（如原料批次变化、设备故障）。
    /// </summary>
    Rule1_BeyondControlLimit = 1,

    /// <summary>
    /// 规则2：连续9点落在中心线同侧。
    /// 概率约为1/256，暗示过程均值发生了持续性偏移
    /// （如熔料温度缓慢漂移、模具磨损积累）。
    /// </summary>
    Rule2_NineConsecutiveSameSide = 2,

    /// <summary>
    /// 规则3：连续6点单调递增或递减（趋势）。
    /// 表明过程正在系统性地向某一方向移动
    /// （如料筒积碳导致背压缓慢增大）。
    /// </summary>
    Rule3_SixConsecutiveTrend = 3,

    /// <summary>
    /// 规则4：连续14点交替上下波动。
    /// 暗示数据来源于两个交替出现的不同过程
    /// （如多穴模具穴间差异、双台机器交替供料）。
    /// </summary>
    Rule4_FourteenAlternating = 4,

    /// <summary>
    /// 规则5：连续3点中有2点落在同侧±2σ以外。
    /// 表明过程均值可能刚发生了较大幅度的突变（约2σ级别的跳变）。
    /// </summary>
    Rule5_TwoBeyondTwoSigma = 5,

    /// <summary>
    /// 规则6：连续5点中有4点落在同侧±1σ以外。
    /// 表明过程存在明显偏移但尚未触发规则1，是早期漂移的预警信号。
    /// </summary>
    Rule6_FourBeyondOneSigma = 6,

    /// <summary>
    /// 规则7：连续15点全部落在±1σ以内（过于集中）。
    /// 看似"稳定"，实际可能是：
    /// 数据被分层（来自多个不同过程混合）、传感器精度不足、或人为篡改数据。
    /// </summary>
    Rule7_FifteenWithinOneSigma = 7,

    /// <summary>
    /// 规则8：连续8点全部落在±1σ以外（两侧都有，但都在1σ以外）。
    /// 暗示过程分布呈双峰（双峰混合分布），
    /// 常见原因：多穴模具穴间差异大，或两个操作班次工艺参数不一致。
    /// </summary>
    Rule8_EightBeyondOneSigma = 8
}
