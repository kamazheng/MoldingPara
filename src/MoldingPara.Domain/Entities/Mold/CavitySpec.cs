namespace MoldingPara.Domain.Entities.Mold;

/// <summary>
/// 单个型腔的技术规格和传感器配置。
/// 每套模具包含一个或多个型腔，每个型腔安装一个腔内压力传感器。
/// 此实体存储传感器的校准系数和量程信息，边缘代理在采集数据时用这些参数将原始传感器信号
/// 转换为正确的物理量（Bar）。
/// </summary>
public class CavitySpec
{
    /// <summary>型腔编号，从1开始计数，与模具设计图上的型腔编号一致（如1号腔、2号腔）。</summary>
    public int CavityNumber { get; set; }

    /// <summary>腔内压力传感器的唯一标识符（如"SN-KIS-2023-001"），
    /// 对应传感器台账，用于校准记录查询和传感器更换追踪。</summary>
    public string SensorId { get; set; } = string.Empty;

    /// <summary>传感器线性校准系数（乘法因子）。
    /// 实际压力 = 原始读数 × CalibrationFactor + OffsetBar。
    /// 正常情况下接近1.0，偏差超过±5%需要重新校准传感器。</summary>
    public double CalibrationFactor { get; set; } = 1.0;

    /// <summary>传感器零点偏移量，单位：Bar。
    /// 实际压力 = 原始读数 × CalibrationFactor + OffsetBar。
    /// 正常情况下接近0.0，用于补偿传感器安装应力导致的零漂。</summary>
    public double OffsetBar { get; set; } = 0.0;

    /// <summary>传感器额定量程上限，单位：Bar。超过此值的读数视为传感器过载，
    /// 触发 FaultScenario.SensorFailure 报警。常见规格：1000 Bar、2000 Bar、3000 Bar。</summary>
    public double MaxRatedPressureBar { get; set; } = 2000.0;

    /// <summary>此型腔传感器是否激活（参与数据采集和质量评估）。
    /// false 表示传感器损坏或型腔关闭，系统跳过此腔的数据，不产生报警。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>型腔在模具中的物理位置描述，如"TopLeft"（左上角）、"Center"（中心）、"BottomRight"（右下角）。
    /// 用于多穴模具的腔间一致性分析和热流道平衡调节。</summary>
    public string Position { get; set; } = string.Empty; // e.g. "TopLeft", "Center"
}
