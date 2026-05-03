namespace MoldingPara.Simulator.Configuration;

/// <summary>
/// 模拟器顶层配置类。
/// 存储整个模拟器的全局设置，包括 MQTT 连接信息和所有虚拟注塑机的列表。
/// 该配置对应 appsettings.json 中的 "Simulator" 节点。
/// </summary>
public class SimulatorConfig
{
    /// <summary>MQTT Broker（消息代理）的主机地址，默认本机</summary>
    public string MqttBrokerHost { get; set; } = "localhost";

    /// <summary>MQTT Broker 的端口号，标准 MQTT 端口为 1883</summary>
    public int MqttBrokerPort { get; set; } = 1883;

    /// <summary>MQTT 连接的用户名，不需要认证时留空</summary>
    public string MqttUsername { get; set; } = string.Empty;

    /// <summary>MQTT 连接的密码，不需要认证时留空</summary>
    public string MqttPassword { get; set; } = string.Empty;

    /// <summary>
    /// 要模拟的注塑机台数（当 Machines 列表为空时自动生成）。
    /// 例如设为 5，则自动创建 IMM-001 到 IMM-005 五台虚拟机器。
    /// </summary>
    public int MachineCount { get; set; } = 5;

    /// <summary>
    /// 各注塑机的详细模拟配置列表。
    /// 若此列表不为空，则按照列表内容逐台创建虚拟机器；若为空，则根据 MachineCount 自动生成默认配置。
    /// </summary>
    public List<MachineSimConfig> Machines { get; set; } = new();

    /// <summary>
    /// 是否在启动时生成参考曲线（黄金标准曲线）。
    /// 参考曲线用于 SPC（统计过程控制）比较，帮助判断当前生产是否在正常范围内。
    /// </summary>
    public bool GenerateReferenceCurves { get; set; } = true;
}

/// <summary>
/// 单台虚拟注塑机的模拟配置。
/// 包含该机器的物理参数、模具信息、材料特性以及计划注入的故障场景。
/// 每台机器都有独立的 ID、公称工艺参数和漂移/故障设置。
/// </summary>
public class MachineSimConfig
{
    /// <summary>机器唯一标识符，例如 "IMM-001"，用于 MQTT 主题路径和日志区分</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>机器显示名称，例如 "Injection Machine 001"，用于看板展示</summary>
    public string MachineName { get; set; } = string.Empty;

    /// <summary>机器所在生产区域，例如 "Area-A"，用于按区域过滤统计</summary>
    public string PlantArea { get; set; } = "Area-A";

    /// <summary>
    /// 加工材料类型，决定工艺温度范围和噪声特性。
    /// 支持：PP（聚丙烯）、ABS（丙烯腈-丁二烯-苯乙烯）、PA66（尼龙66）、PC（聚碳酸酯）、POM（聚甲醛）
    /// </summary>
    public string MaterialType { get; set; } = "ABS"; // PP, ABS, PA66, PC, POM

    /// <summary>模具型腔数量。单腔=1，多腔=2/4/8/16。腔数越多，生产效率越高，但流道平衡也越复杂</summary>
    public int CavityCount { get; set; } = 4;

    /// <summary>
    /// 每个型腔内安装的压力传感器配置列表。
    /// 每个型腔可以有多个传感器（如近浇口、远浇口），在不同位置测量压力分布。
    /// 如果为空，默认每个型腔只有一个 "NearGate" 传感器。
    /// </summary>
    public List<SensorConfig> SensorsPerCavity { get; set; } = new();

    /// <summary>公称（目标）注塑周期时间（秒）。含合模、注射、保压、冷却、开模、顶出全部阶段</summary>
    public double NominalCycleTimeS { get; set; } = 28.5; // 单位：秒(s)

    /// <summary>目标良品率（百分比）。例如 98.5 表示每 100 模次中期望 98.5 模为良品</summary>
    public double GoodPartRatePct { get; set; } = 98.5; // 单位：百分比(%)

    /// <summary>模具编号，用于追溯和质量关联，例如 "MOLD-001"</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>公称注射压力（巴）。注射阶段液压系统向螺杆施加的目标压力</summary>
    public double NominalInjectionPressureBar { get; set; } = 850.0; // 单位：巴(Bar)

    /// <summary>公称保压压力（巴）。充填完成后维持的保持压力，用于补偿材料冷却收缩</summary>
    public double NominalPackingPressureBar { get; set; } = 600.0; // 单位：巴(Bar)

    /// <summary>公称缓冲垫量（毫米）。螺杆前端留存熔体的距离，反映计量精度；过大或过小均影响重量稳定性</summary>
    public double NominalCushionMm { get; set; } = 5.5; // 单位：毫米(mm)

    /// <summary>公称喷嘴温度（摄氏度）。熔体离开料筒进入模具前的最终温度控制点</summary>
    public double NominalNozzleTempDegC { get; set; } = 240.0; // 单位：摄氏度(°C)

    /// <summary>公称模具温度（摄氏度）。模具冷却水维持的目标温度，影响冷却速率和制品外观</summary>
    public double NominalMoldTempDegC { get; set; } = 60.0; // 单位：摄氏度(°C)

    /// <summary>
    /// 计划注入的故障场景列表。
    /// 可配置多个故障，按模次顺序依次触发，用于测试边缘代理的故障识别能力。
    /// 例如：第 50 模次开始出现 3 模短射，第 150 模次开始出现 2 模飞边。
    /// </summary>
    public List<ScheduledFaultConfig> ScheduledFaults { get; set; } = new();

    /// <summary>是否启用工艺参数漂移模拟。开启后，参数会随模次缓慢偏移，模拟真实机器老化/磨损效应</summary>
    public bool EnableDrift { get; set; } = true;

    /// <summary>
    /// 每 100 模次的漂移速率（百分比/100模）。
    /// 例如 0.1 表示每 100 模垫量漂移约 0.1% 的标称值，模拟螺杆磨损导致的长期偏移。
    /// </summary>
    public double DriftRatePctPerHundredShots { get; set; } = 0.1; // 单位：百分比/100模
}

/// <summary>
/// 计划故障注入配置。
/// 定义在某台机器的特定模次范围内触发某类故障，以验证系统的故障检测和报警能力。
/// 例如：从第 100 模开始，连续 5 模以 90% 概率触发"短射"（ShortShot）故障。
/// </summary>
public class ScheduledFaultConfig
{
    /// <summary>
    /// 故障场景名称。支持的场景：
    /// "ShortShot"（短射）、"Flash"（飞边）、"SinkMark"（缩痕）、
    /// "GateStringing"（拉丝）、"Splay"（银纹）、"Warpage"（翘曲）、
    /// "SensorFailure"（传感器故障）、"OverPacking"（过保压）
    /// </summary>
    public string Scenario { get; set; } = string.Empty; // "ShortShot", "Flash", etc.

    /// <summary>故障开始触发的模次编号（从 1 开始计数）</summary>
    public int StartShot { get; set; }

    /// <summary>故障持续的模次数量。例如 3 表示连续 3 模都可能触发此故障</summary>
    public int DurationShots { get; set; } = 3;

    /// <summary>
    /// 每模次触发故障的概率（0.0 ~ 1.0）。
    /// 1.0 表示必定触发，0.8 表示 80% 概率触发，模拟现实中的随机性。
    /// </summary>
    public double Probability { get; set; } = 1.0;
}

/// <summary>
/// 单个压力传感器的配置。
/// 描述传感器在型腔内的安装位置和物理特性。
/// 不同位置的传感器会看到不同的压力曲线：
///   - 近浇口传感器：压力最先到达、峰值最高
///   - 远浇口传感器：压力到达延迟、峰值较低（流道压降）
///   - 中部传感器：压力介于两者之间
/// </summary>
public class SensorConfig
{
    /// <summary>
    /// 传感器位置标识。
    /// 常见位置："NearGate"（近浇口）、"FarGate"（远浇口）、"Center"（中部）、"Runner"（流道）
    /// </summary>
    public string Position { get; set; } = "NearGate";

    /// <summary>
    /// 传感器在型腔内的序号（从 1 开始），用于区分同一型腔内的多个传感器。
    /// </summary>
    public int SensorIndex { get; set; } = 1;

    /// <summary>
    /// 该传感器位置相对于近浇口的压力衰减系数（0.0 ~ 1.0）。
    /// 近浇口 = 1.0（无衰减），远浇口通常 = 0.70~0.85（流道损失 15~30%）。
    /// 中部 ≈ 0.88~0.92。流道 ≈ 0.60~0.75。
    /// </summary>
    public float PressureAttenuationFactor { get; set; } = 1.0f;

    /// <summary>
    /// 该传感器位置相对于近浇口的压力到达延迟（毫秒）。
    /// 近浇口 = 0ms，远浇口通常 = 20~80ms（取决于流道长度和注射速度）。
    /// </summary>
    public float DelayMs { get; set; } = 0f;
}
