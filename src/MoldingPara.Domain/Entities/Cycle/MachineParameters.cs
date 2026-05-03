namespace MoldingPara.Domain.Entities.Cycle;

/// <summary>
/// 注塑机单周期工艺参数快照（不可变记录类型）。
/// 同时记录设定值（Setpoint）和实际值（Actual），两者的偏差可用于过程稳定性分析。
/// 涵盖注射、保压、料筒温度、模具温度、冷却、塑化和锁模七大工艺区段。
/// 使用 record 类型确保数据一旦捕获就不会被意外修改。
/// </summary>
public record MachineParameters
{
    // ──────────────── 注射阶段 (Injection Phase) ────────────────

    /// <summary>注射速度设定值，单位：mm/s（毫米/秒）。控制熔料进入型腔的快慢。</summary>
    public double InjectionSpeedSetpointMmS { get; init; }

    /// <summary>注射速度实际值，单位：mm/s。与设定值偏差过大说明液压系统响应异常。</summary>
    public double InjectionSpeedActualMmS { get; init; }

    /// <summary>注射压力设定值（最大限压），单位：Bar。超过此压力时机器自动降速保护。</summary>
    public double InjectionPressureSetpointBar { get; init; }

    /// <summary>注射阶段实测最大压力，单位：Bar。反映充填阻力，与型腔压力峰值正相关。</summary>
    public double InjectionPressureActualBar { get; init; }

    /// <summary>V/P切换位置（速度控制切换到压力控制的螺杆位置），单位：mm。是控制飞边和短射的关键参数。</summary>
    public double SwitchoverPositionMm { get; init; }

    // ──────────────── 保压/补料阶段 (Packing / Holding) ────────────────

    /// <summary>保压压力设定值，单位：Bar。保压期间维持的恒定压力，用于补偿熔料冷却收缩。</summary>
    public double PackingPressureSetpointBar { get; init; }

    /// <summary>保压压力实际值，单位：Bar。与设定值偏差反映液压系统保压精度。</summary>
    public double PackingPressureActualBar { get; init; }

    /// <summary>保压时间设定值，单位：s（秒）。应大于浇口冻封时间，否则会产生缩痕。</summary>
    public double PackingTimeSetpointS { get; init; }

    /// <summary>保压时间实际值，单位：s。</summary>
    public double PackingTimeActualS { get; init; }

    // ──────────────── 料筒温度区段 (Barrel Temperature Zones) ────────────────
    // 区段编号：1=后段（进料口）→ 5=前段（接喷嘴），温度通常呈梯度递增。

    /// <summary>料筒各温区设定温度数组（1号区到5号区），单位：°C（摄氏度）。</summary>
    public double[] BarrelTempSetpointsDegC { get; init; } = Array.Empty<double>();

    /// <summary>料筒各温区实际温度数组（1号区到5号区），单位：°C。与设定值偏差>±5°C时应触发报警。</summary>
    public double[] BarrelTempActualsDegC { get; init; } = Array.Empty<double>();

    /// <summary>喷嘴温度设定值，单位：°C。喷嘴温度直接影响熔料流动性和拉丝现象。</summary>
    public double NozzleTempSetpointDegC { get; init; }

    /// <summary>喷嘴温度实际值，单位：°C。</summary>
    public double NozzleTempActualDegC { get; init; }

    // ──────────────── 模具温度 (Mold Temperatures) ────────────────

    /// <summary>定模（固定侧）冷却水设定温度，单位：°C。影响产品外观面和冷却均匀性。</summary>
    public double MoldTempSetpointFixedDegC { get; init; }

    /// <summary>动模（移动侧）冷却水设定温度，单位：°C。</summary>
    public double MoldTempSetpointMovingDegC { get; init; }

    /// <summary>定模实际温度，单位：°C。与设定值偏差过大会导致翘曲变形。</summary>
    public double MoldTempActualFixedDegC { get; init; }

    /// <summary>动模实际温度，单位：°C。</summary>
    public double MoldTempActualMovingDegC { get; init; }

    // ──────────────── 冷却阶段 (Cooling) ────────────────

    /// <summary>冷却时间设定值，单位：s。应足够长使产品在开模时不变形。</summary>
    public double CoolingTimeSetpointS { get; init; }

    /// <summary>冷却时间实际值，单位：s。</summary>
    public double CoolingTimeActualS { get; init; }

    // ──────────────── 塑化/计量阶段 (Plastication / Metering) ────────────────

    /// <summary>背压设定值，单位：Bar。塑化时螺杆后退的阻力，影响熔料均匀性和混色效果。</summary>
    public double BackPressureSetpointBar { get; init; }

    /// <summary>背压实际值，单位：Bar。</summary>
    public double BackPressureActualBar { get; init; }

    /// <summary>螺杆转速设定值，单位：RPM（转/分钟）。影响塑化时间和剪切热。</summary>
    public double ScrewSpeedSetpointRpm { get; init; }

    /// <summary>螺杆转速实际值，单位：RPM。</summary>
    public double ScrewSpeedActualRpm { get; init; }

    /// <summary>注射结束后螺杆前端剩余熔料的长度（缓冲量），单位：mm。
    /// 缓冲量应稳定（通常3~8mm），波动大说明计量不稳定，可能导致重量不一致。</summary>
    public double CushionPositionMm { get; init; }

    /// <summary>本次周期实际注射重量，单位：g（克）。由机器称重或体积×密度计算得出。</summary>
    public double ShotWeightActualG { get; init; }

    // ──────────────── 锁模机构 (Clamp) ────────────────

    /// <summary>锁模力实际值，单位：kN（千牛）。应足够抵抗型腔内压力，防止产生飞边。</summary>
    public double ClampForceActualKn { get; init; }

    /// <summary>开模后动模板停止位置，单位：mm。影响机械手取件空间和开模时间。</summary>
    public double MoldOpenPositionMm { get; init; }
}
