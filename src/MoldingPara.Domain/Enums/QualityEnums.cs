namespace MoldingPara.Domain.Enums;

/// <summary>
/// 注塑件质量判定结果枚举。
/// 边缘代理对每个注塑周期产出的零件给出四种质量分级，
/// 决定该零件应进入哪个分拣箱。
/// </summary>
public enum QualityResult
{
    /// <summary>合格品：所有监测参数均在规格限内，可直接流入下道工序。</summary>
    Good = 0,

    /// <summary>可疑品：参数轻微偏离但未超出规格，需要抽检或人工复核后再流出。</summary>
    Suspect = 1,

    /// <summary>废品：参数超出规格限，必须隔离报废，不得流入客户。</summary>
    Scrap = 2,

    /// <summary>返工品：存在缺陷但经过补充处理（如毛刺修整）后可能达到合格标准。</summary>
    Rework = 3
}

/// <summary>
/// 质量决策来源枚举。
/// 记录是谁（哪个系统或人员）做出了最终质量判定，用于审计追溯。
/// </summary>
public enum DecisionSource
{
    /// <summary>边缘代理自动决策：由本机EdgeAgent实时算法判定，延迟目标 &lt;10ms。</summary>
    EdgeAgent = 0,

    /// <summary>中心服务器决策：由MoldingPara.Server的综合分析模型覆盖边缘判定。</summary>
    Server = 1,

    /// <summary>人工决策：操作员或质量工程师通过HMI界面手动复核并修改判定结果。</summary>
    Manual = 2
}

/// <summary>
/// 质量违规类型枚举。
/// 描述参数超出哪条限制线，帮助工程师快速定位问题根因。
/// LSL = 下规格限（Lower Specification Limit），USL = 上规格限（Upper Specification Limit）。
/// </summary>
public enum ViolationType
{
    /// <summary>低于下规格限：实测值低于LSL，零件可能欠填充（短射）或尺寸偏小。</summary>
    BelowLSL = 0,

    /// <summary>高于上规格限：实测值高于USL，零件可能过保压或尺寸偏大。</summary>
    AboveUSL = 1,

    /// <summary>接近下规格限（警告区）：实测值虽未超限但进入LSL附近的警戒带，需关注趋势。</summary>
    NearLSL = 2,

    /// <summary>接近上规格限（警告区）：实测值虽未超限但进入USL附近的警戒带，需关注趋势。</summary>
    NearUSL = 3,

    /// <summary>SPC统计过程控制规则违反：参数值触发威斯康辛电气规则（如连续8点偏移），暗示过程漂移。</summary>
    SpcViolation = 4,

    /// <summary>压力曲线形态偏差：当前腔内压力曲线与黄金参考曲线的余弦相似度低于阈值。</summary>
    CurveDeviation = 5,

    /// <summary>传感器故障：压力传感器信号异常（如超量程、全零、信号中断），数据不可信。</summary>
    SensorFault = 6
}

/// <summary>
/// 分拣箱目标枚举。
/// 对应物理分拣系统的出料槽编号，边缘代理通过MQTT指令驱动气动分拣机构。
/// </summary>
public enum SortingBin
{
    /// <summary>合格品箱（1号槽）：接收QualityResult.Good的零件，直接流向包装或下道工序。</summary>
    Good = 1,

    /// <summary>废品箱（2号槽）：接收QualityResult.Scrap的零件，等待报废处理。</summary>
    Scrap = 2,

    /// <summary>可疑品箱（3号槽）：接收QualityResult.Suspect或Rework的零件，等待人工复核。</summary>
    Suspect = 3
}
