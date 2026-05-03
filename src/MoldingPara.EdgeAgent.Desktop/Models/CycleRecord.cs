namespace MoldingPara.EdgeAgent.Desktop.Models;

/// <summary>
/// 单个模腔的特征数据记录。
/// 一套模具可以有多个模腔（例如8腔模），每个模腔在同一注射周期内都会产生独立的压力特征。
/// 该类保存从压力曲线中提取出来的关键特征值，用于质量分析和SPC统计。
/// </summary>
public class CavityFeatureRecord
{
    /// <summary>模腔编号（从1开始），用于区分同一套模具中的不同腔体。</summary>
    public int CavityNumber { get; set; }

    /// <summary>
    /// 传感器位置标识，描述该传感器在型腔中的安装位置。
    /// 常见位置："NearGate"（近浇口）、"FarGate"（远浇口）、"Center"（中部）。
    /// 默认 "NearGate" 表示唯一或最靠近浇口的传感器。
    /// </summary>
    public string SensorPosition { get; set; } = "NearGate";

    /// <summary>
    /// 传感器在型腔内的序号（从 1 开始），用于区分同一型腔内的多个传感器。
    /// </summary>
    public int SensorIndex { get; set; } = 1;

    /// <summary>该模腔在本周期内达到的最高压力（Bar，巴）。峰值压力反映注射充填是否充分。</summary>
    public double PeakPressureBar { get; set; }

    /// <summary>从注射开始到压力达到峰值所经历的时间（ms，毫秒）。越快说明充填越迅速。</summary>
    public double TimeToPeakMs { get; set; }

    /// <summary>充填阶段持续时间（ms，毫秒）。即熔料从开始注入到充满模腔所需的时间。</summary>
    public double FillTimeMs { get; set; }

    /// <summary>整条压力曲线的面积（Bar·ms，巴·毫秒）。面积代表总做功量，与零件密度相关。</summary>
    public double AreaUnderCurveBarMs { get; set; }

    /// <summary>浇口冻结时间（ms，毫秒）。浇口冻结后保压停止起效，冻结时间决定最终零件重量。</summary>
    public double GateFreezingTimeMs { get; set; }

    /// <summary>充填阶段压力曲线面积（Bar·ms）。仅统计充填段，不含保压段，用于分析充填工艺稳定性。</summary>
    public double FillPhaseAucBarMs { get; set; }

    /// <summary>保压阶段压力曲线面积（Bar·ms）。反映保压补缩是否充分，与缩痕、翘曲等缺陷相关。</summary>
    public double PackingPhaseAucBarMs { get; set; }
}

/// <summary>
/// 一个注射成型周期的完整记录，包含机台信息、工艺参数、质量判定结果及各模腔特征数据。
/// 每完成一次注射—保压—冷却—开模动作，即产生一条 CycleRecord，
/// 由 MqttEdgeService 解析 MQTT 消息后创建，并推送给各 ViewModel 进行显示和分析。
/// </summary>
public class CycleRecord
{
    /// <summary>注塑机编号（如 "IMM-001"），用于在多机监控时区分数据来源。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>周期序号，从1开始自增，可用于横坐标（SPC趋势图的X轴）。</summary>
    public int CycleNumber { get; set; }

    /// <summary>该周期完成时的时间戳，默认取当前时刻，用于报警日志和历史追溯。</summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

    /// <summary>
    /// 质量判定结果，由边缘代理的质量评估管线输出。
    /// 取值范围：
    ///   "Good"    — 合格品，进入料仓1
    ///   "Suspect" — 疑似品，进入料仓2，需进一步抽检
    ///   "Scrap"   — 废品，进入料仓3，直接丢弃
    /// </summary>
    public string QualityResult { get; set; } = "Good";

    /// <summary>
    /// 分拣料仓编号（1、2 或 3），由质量判定结果决定。
    /// 1=合格料仓，2=疑似料仓，3=废品料仓。对应实体分拣门控制信号。
    /// </summary>
    public int SortingBin { get; set; } = 1;

    /// <summary>注射压力（Bar，巴）。过低会导致短射，过高会产生飞边。</summary>
    public double InjectionPressureBar { get; set; }

    /// <summary>缓冲量（mm，毫米）。螺杆在注射结束后剩余的熔料厚度，过小会导致保压不足。</summary>
    public double CushionMm { get; set; }

    /// <summary>保压压力（Bar，巴）。保压阶段用于补缩，防止零件在冷却时出现缩痕。</summary>
    public double PackingPressureBar { get; set; }

    /// <summary>整个注射周期时间（s，秒）。包含注射+保压+冷却+开模+顶出全部动作耗时。</summary>
    public double CycleTimeSeconds { get; set; }

    /// <summary>喷嘴温度（°C，摄氏度）。影响熔体粘度，温度过低会堵塞喷嘴，过高会降解材料。</summary>
    public double NozzleTempDegC { get; set; }

    /// <summary>本周期内所有模腔的压力特征数据列表。列表长度等于模具的模腔数量。</summary>
    public List<CavityFeatureRecord> CavityFeatures { get; set; } = new();

    /// <summary>
    /// 根据质量判定结果返回对应的显示颜色（十六进制颜色字符串），
    /// 用于在质量看板和报警列表中以颜色直觉区分合格/疑似/废品。
    ///   合格 → 绿色 #2ECC71
    ///   疑似 → 橙色 #F39C12
    ///   废品 → 红色 #E74C3C
    ///   其他 → 灰色 #95A5A6
    /// </summary>
    public string QualityColor => QualityResult switch
    {
        "Good"    => "#2ECC71",  // 合格 → 绿色
        "Suspect" => "#F39C12",  // 疑似 → 橙色
        "Scrap"   => "#E74C3C",  // 废品 → 红色
        "Pending" => "#3498DB",  // 待判定 → 蓝色（等待 EdgeAgent 质量判定）
        _         => "#95A5A6"   // 未知 → 灰色
    };
}
