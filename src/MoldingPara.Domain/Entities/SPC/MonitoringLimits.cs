namespace MoldingPara.Domain.Entities.SPC;

/// <summary>
/// 过程参数监控限配置实体。
/// 存储某台机器某个参数的全套监控边界值：
///   - 规格限（USL/LSL）：由工程师根据产品图纸设定，超出则产品不合格；
///   - 控制限（UCL/LCL）：由SPC统计计算得出（±3σ），超出说明过程不受控；
///   - 预警限（UWL/LWL）：通常设为±2σ，进入警戒带时给出早期预警。
/// 此配置存储在数据库中，质量评估管线在每次周期评估前加载有效配置。
/// </summary>
public class MonitoringLimits
{
    /// <summary>配置记录唯一ID（数据库主键）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>机器ID，标识此限制配置属于哪台注塑机。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>参数名称，如"PeakPressureBar"、"FillTimeMs"，与 CavityPressureFeatures 属性名一致。</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>型腔上下文，"Cavity1"表示仅适用于1号腔，"All"表示适用于所有腔的通用限制。</summary>
    public string CavityContext { get; set; } = string.Empty; // "Cavity1", "All"

    /// <summary>规格上限（Upper Specification Limit），超出此值产品判为废品或需返工。</summary>
    public double UpperSpecLimit { get; set; }

    /// <summary>规格下限（Lower Specification Limit），低于此值产品判为废品或需返工。</summary>
    public double LowerSpecLimit { get; set; }

    /// <summary>统计控制上限（Upper Control Limit），= 均值 + 3σ，由历史数据SPC计算得出。</summary>
    public double UpperControlLimit { get; set; }

    /// <summary>统计控制下限（Lower Control Limit），= 均值 - 3σ，由历史数据SPC计算得出。</summary>
    public double LowerControlLimit { get; set; }

    /// <summary>预警上限（Upper Warning Limit），通常 = 均值 + 2σ，进入此区域触发早期预警而非报废。</summary>
    public double UpperWarnLimit { get; set; }

    /// <summary>预警下限（Lower Warning Limit），通常 = 均值 - 2σ。</summary>
    public double LowerWarnLimit { get; set; }

    /// <summary>参数标称值（目标值/名义值），通常是规格中值：(USL + LSL) / 2。</summary>
    public double NominalValue { get; set; }

    /// <summary>此配置是否当前生效。false 时配置被忽略，不参与质量评估。用于快速禁用某项监控而无需删除记录。</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>参数单位字符串，如"Bar"（压力）、"ms"（时间）、"°C"（温度），供HMI显示用。</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>配置最后更新时间（UTC），用于判断配置是否需要重新加载。</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>最后修改此配置的用户工号，用于操作审计。</summary>
    public string UpdatedBy { get; set; } = string.Empty;
}
