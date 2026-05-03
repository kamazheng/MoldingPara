namespace MoldingPara.Domain.Entities.Cycle;

/// <summary>
/// 注塑周期各阶段实际耗时分解（不可变记录类型）。
/// 将一个完整注塑周期拆分为7个子阶段，每个阶段的时长都是工艺优化和故障诊断的依据。
/// 所有时间单位均为毫秒(ms)，精度与1000Hz压力采样同步。
/// TotalCycleMs 应等于各子阶段之和（允许微小误差）。
/// </summary>
public record CyclePhaseTimings
{
    /// <summary>合模时间，单位：ms。从合模指令发出到锁模力达到设定值的用时。
    /// 过长可能意味着模具导柱磨损或锁模机构卡滞。</summary>
    public double MoldClosingMs { get; init; }

    /// <summary>注射时间，单位：ms。从螺杆开始前进（注射开始）到V/P切换点的用时。
    /// 反映充填速率，是控制短射和飞边的关键时间窗口。</summary>
    public double InjectionMs { get; init; }

    /// <summary>保压时间，单位：ms。从V/P切换到保压结束（螺杆开始后退塑化）的用时。
    /// 应覆盖整个浇口冻封过程，否则会产生缩痕或尺寸偏小。</summary>
    public double PackingMs { get; init; }

    /// <summary>冷却时间，单位：ms。从保压结束到开模指令发出的用时。
    /// 影响产品内部应力和脱模变形，是影响总周期时间的最大单一因素。</summary>
    public double CoolingMs { get; init; }

    /// <summary>塑化/计量时间，单位：ms。螺杆旋转将下一模原料熔融计量所需的时间。
    /// 通常与冷却并行进行；若塑化时间 > 冷却时间，则塑化成为瓶颈，延长总周期。</summary>
    public double PlasticationMs { get; init; }

    /// <summary>开模时间，单位：ms。从开模指令到动模板到达开模终点位置的用时。</summary>
    public double MoldOpeningMs { get; init; }

    /// <summary>顶出时间，单位：ms。从顶出销前进到产品完全脱模（机械手取件完成）的用时。</summary>
    public double EjectionMs { get; init; }

    /// <summary>总周期时间，单位：ms。从合模开始到下一次合模开始的完整时间，
    /// 是生产产能的核心指标。目标：所有子阶段用时之和。</summary>
    public double TotalCycleMs { get; init; }
}
