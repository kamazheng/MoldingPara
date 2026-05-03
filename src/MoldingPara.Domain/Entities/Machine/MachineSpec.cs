namespace MoldingPara.Domain.Entities.Machine;

/// <summary>
/// 注塑机硬件规格参数（不可变记录类型）。
/// 存储注塑机的固定技术参数，这些参数由机器出厂铭牌决定，不随生产过程变化。
/// 用于判断模具和工艺参数是否在机器能力范围内，也用于HMI的机器信息展示页面。
/// </summary>
public record MachineSpec
{
    /// <summary>最大锁模力，单位：kN（千牛）。决定机器能加工的最大投影面积，
    /// 必须大于注射时型腔内压力产生的开模力，否则会产生飞边。
    /// 例如：1600kN机器适合最大型腔投影面积约320cm²（以500 Bar型腔压力计算）。</summary>
    public double ClampingForceKn { get; init; }

    /// <summary>螺杆直径，单位：mm（毫米）。影响注射压力（螺杆越小压力越高）和塑化能力，
    /// 常见规格：32mm、40mm、50mm、60mm。与最大注射量和注射压力互相制约。</summary>
    public double ScrewDiameterMm { get; init; }

    /// <summary>最大注射压力，单位：Bar。取决于液压系统和螺杆直径，
    /// 通常为1500~2500 Bar，高端精密机器可达3000 Bar。</summary>
    public double MaxInjectionPressureBar { get; init; }

    /// <summary>理论最大注射量（以PS/ABS为基准），单位：g（克）。
    /// 实际注射量应控制在额定量的20%~80%范围内，以获得最稳定的计量精度。</summary>
    public double MaxShotWeightG { get; init; }

    /// <summary>设备制造商名称，如"震雄(Chen Hsong)"、"海天(Haitian)"、"恩格尔(Engel)"。</summary>
    public string Manufacturer { get; init; } = string.Empty;

    /// <summary>机器型号，如"MA1600/370e"，用于查询技术手册和备件清单。</summary>
    public string ModelNumber { get; init; } = string.Empty;

    /// <summary>料筒温控区段数量，默认5区（1号区后段到5号区前段）。
    /// 高档精密机器可能有6~7区，加上喷嘴区，总计6~8个温控点。</summary>
    public int TemperatureZoneCount { get; init; } = 5;
}
