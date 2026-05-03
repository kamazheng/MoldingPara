using MoldingPara.Domain.Entities.SPC;

namespace MoldingPara.Domain.Entities;

/// <summary>
/// 过程监控配置实体。
/// 为特定机器和模具组合定义完整的质量评估规则集，包括：
///   - 各工艺参数的规格限和控制限（MonitoringLimits 列表）；
///   - 腔内压力曲线的监控限；
///   - 曲线偏差容差百分比；
///   - 各功能模块的开关（SPC报警、曲线比较、自动分拣）。
/// 边缘代理（EdgeAgent）在每次质量评估前加载当前生效的配置（IsActive=true），
/// 切换模具或产品时更新此配置即可调整监控策略，无需修改代码。
/// </summary>
public class ProcessMonitoringConfig
{
    /// <summary>配置记录唯一ID（数据库主键）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>此配置适用的机器ID（对应 InjectionMachine.MachineId）。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>此配置适用的模具ID（对应 MoldInfo.MoldId）。
    /// 不同模具（产品）对应不同的工艺参数范围，因此需要独立的监控配置。</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>配置名称，人类可读的标识，如"PA66-油管接头-标准监控"。</summary>
    public string ConfigName { get; set; } = string.Empty;

    /// <summary>此配置是否当前生效。同一机器/模具组合同一时刻只能有一条IsActive=true的配置。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>工艺参数监控限列表（如峰值压力、填充时间、保压时间等），
    /// 每个参数对应一个 MonitoringLimits 配置项。</summary>
    public List<MonitoringLimits> ParameterLimits { get; set; } = new();

    /// <summary>腔内压力曲线特征量的监控限列表（如压力曲线面积、峰值等的腔级别限制），
    /// 支持不同型腔设置不同的限制（CavityContext区分）。</summary>
    public List<MonitoringLimits> CavityPressureLimits { get; set; } = new();

    /// <summary>曲线形态偏差容差百分比（基于余弦相似度）。默认10%，
    /// 即余弦相似度低于0.90时判定曲线异常。数值越小判定越严格。</summary>
    public double CurveDeviationTolerancePct { get; set; } = 10.0;

    /// <summary>是否启用SPC统计报警（威斯康辛电气8条规则检验）。
    /// false时仍计算SPC但不产生报警，适用于新工艺稳定阶段或模具调试期间。</summary>
    public bool EnableSpcAlarms { get; set; } = true;

    /// <summary>是否启用腔内压力曲线与参考曲线的余弦相似度比较。
    /// false时跳过曲线比较步骤，适用于首次生产尚无参考曲线的情形。</summary>
    public bool EnableCurveComparison { get; set; } = true;

    /// <summary>是否启用自动分拣（边缘代理自动向分拣机构下发MQTT指令）。
    /// false时质量判定结果仅显示在HMI上，不驱动物理分拣动作（适用于调试或人工分拣模式）。</summary>
    public bool AutoSortingEnabled { get; set; } = true;

    /// <summary>配置创建时间（UTC），记录首次建立的时间。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>配置最后修改时间（UTC），修改任何字段时更新此时间，用于检测配置是否需要重新加载。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最后修改此配置的操作员工号，用于操作审计。</summary>
    public string UpdatedBy { get; set; } = string.Empty;
}
