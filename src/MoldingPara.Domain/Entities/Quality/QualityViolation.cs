using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.Quality;

/// <summary>
/// 质量违规详情实体。
/// 描述一次质量判定中，某个具体参数的某条具体违规信息。
/// 一个 QualityDecision 可以包含多条 QualityViolation，
/// 每条对应一个不同的违规参数或不同的违规类型（如同时超USL又触发SPC规则）。
/// </summary>
public class QualityViolation
{
    /// <summary>违规参数名称，如"PeakPressureBar"（峰值压力）、"FillTimeMs"（填充时间）。
    /// 与 MonitoringLimits.ParameterName 一致，方便关联查找限制配置。</summary>
    public string ParameterName { get; set; } = string.Empty;

    /// <summary>违规类型：低于下限(BelowLSL)、高于上限(AboveUSL)、SPC规则触发、曲线偏差等。</summary>
    public ViolationType ViolationType { get; set; }

    /// <summary>违规发生时该参数的实际测量值，单位与参数名一致（如峰值压力单位为Bar）。</summary>
    public double ActualValue { get; set; }

    /// <summary>被突破的限制值（USL、LSL 或 SPC控制限），与 ActualValue 对比可直观看出超限幅度。</summary>
    public double LimitValue { get; set; }

    /// <summary>型腔上下文标识，如"Cavity1"（1号腔）、"All"（全腔通用）。
    /// 多穴模具中区分是哪个型腔的违规，方便定位是模具局部问题还是全局问题。</summary>
    public string CavityContext { get; set; } = string.Empty;

    /// <summary>人类可读的违规描述文字，由算法自动生成，例如：
    /// "Cavity2 PeakPressure 850.2 Bar exceeds USL 800.0 Bar (+6.3%)"。</summary>
    public string Description { get; set; } = string.Empty;
}
