namespace MoldingPara.Shared.Messages;

/// <summary>
/// 压力曲线实时数据包，对应 MQTT 主题 molding/{machineId}/cavity/pressure/live。
/// 由于压力曲线数据量较大，一个完整的周期曲线会被拆分成多个数据块（Chunk）依次发布，
/// 通过 ChunkIndex、IsFirst、IsLast 字段可以在接收端重新拼接完整曲线。
///
/// 多传感器支持：每个型腔可安装多个压力传感器（近浇口、远浇口等），
/// 通过 SensorPosition 和 SensorIndex 字段区分同一型腔的不同传感器数据流。
/// </summary>
public class PressureLivePayload
{
    /// <summary>当前数据块所属的模腔编号（从1开始）。多腔模具每个模腔单独发布。</summary>
    public int Cavity { get; set; }

    /// <summary>
    /// 传感器位置标识，描述该传感器在型腔中的安装位置。
    /// 常见位置："NearGate"（近浇口）、"FarGate"（远浇口）、"Center"（中部）、"Runner"（流道）。
    /// 默认 "NearGate" 表示唯一或最靠近浇口的传感器。
    /// </summary>
    public string SensorPosition { get; set; } = "NearGate";

    /// <summary>
    /// 传感器在型腔内的序号（从 1 开始），用于区分同一型腔内的多个传感器。
    /// </summary>
    public int SensorIndex { get; set; } = 1;

    /// <summary>周期唯一ID（Unix时间戳毫秒值），用于将同一周期内多个数据块关联起来。</summary>
    public long CycleId { get; set; }

    /// <summary>当前数据块的序号（从0开始）。接收端按此顺序拼接压力点序列。</summary>
    public int ChunkIndex { get; set; }

    /// <summary>是否为该模腔本周期的第一个数据块。接收端收到 IsFirst=true 时应清空历史缓冲区。</summary>
    public bool IsFirst { get; set; }

    /// <summary>是否为该模腔本周期的最后一个数据块。接收端收到 IsLast=true 时可触发曲线绘制完成逻辑。</summary>
    public bool IsLast { get; set; }

    /// <summary>本数据块包含的压力值数组（Bar，巴）。与 TimeOffsets 数组一一对应，共同构成时间-压力坐标点。</summary>
    public double[] Pressures { get; set; } = Array.Empty<double>();

    /// <summary>每个压力采样点相对于周期开始的时间偏移（ms，毫秒）。与示波器X轴对齐，用于精确绘制曲线。</summary>
    public float[] TimeOffsets { get; set; } = Array.Empty<float>();

    /// <summary>
    /// 当前注射工艺阶段名称，便于在示波器上用颜色区分各阶段。
    /// 可能的值：MoldClose（合模）、Inject（注射）、Pack（保压）、Cool（冷却）、MoldOpen（开模）、Eject（顶出）、Idle（待机）。
    /// </summary>
    public string Phase { get; set; } = string.Empty;

    /// <summary>该数据包的发布时间戳（ISO 8601格式字符串），用于日志追踪和延迟诊断。</summary>
    public string Timestamp { get; set; } = string.Empty;
}
