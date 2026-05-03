using MoldingPara.Domain.Entities.Cycle;

namespace MoldingPara.Domain.Interfaces;

/// <summary>
/// 腔内压力曲线分析器接口。
/// 定义对注塑机腔内压力曲线进行信号处理、特征提取和异常检测的能力。
/// 实现类为 CavityPressureAnalyzer，被质量评估管线（IQualityEvaluator）调用。
/// 算法参考 RJG eDart 系统的包络线监控和余弦相似度比较方法。
/// </summary>
public interface ICavityPressureAnalyzer
{
    /// <summary>
    /// 从压力曲线中提取关键特征量。
    /// 内部会先进行噪声滤波和基线漂移补偿，再提取峰值压力、填充时间、曲线面积等特征。
    /// 这些特征量是SPC监控和质量判定的核心输入变量。
    /// </summary>
    /// <param name="curve">原始腔内压力曲线（含时间戳和压力值数组）。</param>
    /// <returns>包含10个关键特征量的 CavityPressureFeatures 对象。</returns>
    CavityPressureFeatures ExtractFeatures(CavityPressureCurve curve);

    /// <summary>
    /// 判断实际曲线是否相对于参考曲线发生了异常偏差。
    /// 通过计算余弦相似度进行形态比较，相似度低于阈值则判为异常。
    /// </summary>
    /// <param name="actual">本次采集的实际压力曲线。</param>
    /// <param name="reference">黄金参考曲线（由工艺工程师确认的标准曲线）。null或空曲线时直接返回false。</param>
    /// <param name="tolerancePct">允许的最大偏差百分比（如10表示允许10%的形态差异）。</param>
    /// <returns>true 表示曲线异常（偏差超出容差）；false 表示曲线正常。</returns>
    bool IsAnomalous(CavityPressureCurve actual, CavityPressureCurve? reference, double tolerancePct);

    /// <summary>
    /// 计算压力曲线在指定时间段内的积分（曲线下面积）。
    /// 使用梯形积分法（Trapezoidal Rule）计算，单位：Bar·ms。
    /// 可指定时间范围以单独计算填充段或保压段的局部积分。
    /// </summary>
    /// <param name="curve">压力曲线。</param>
    /// <param name="startMs">积分起始时间，单位ms，默认从曲线开头。</param>
    /// <param name="endMs">积分终止时间，单位ms，默认到曲线末尾。</param>
    /// <returns>指定时间段内的压力积分值（Bar·ms）。</returns>
    double ComputeIntegral(CavityPressureCurve curve, float startMs = 0f, float endMs = float.MaxValue);

    /// <summary>
    /// 计算两条压力曲线之间的余弦相似度（Cosine Similarity）。
    /// 将曲线重采样到相同长度（最多500点）后计算向量内积，
    /// 结果范围0~1，1.0表示完全相同形态，越接近0表示形态差异越大。
    /// 与欧式距离相比，余弦相似度对幅度缩放不敏感，更专注于曲线形态（趋势）比较。
    /// </summary>
    /// <param name="a">曲线A（通常为实际曲线）。</param>
    /// <param name="b">曲线B（通常为参考曲线）。</param>
    /// <returns>余弦相似度，范围 [0, 1]。</returns>
    double ComputeCosineSimilarity(CavityPressureCurve a, CavityPressureCurve b);

    /// <summary>
    /// 从一批合格品历史曲线中计算包络线上下带（Envelope Monitoring）。
    /// 这是 RJG eDart 系统的核心监控方法：比简单的±%容差更紧密，
    /// 能准确反映每个时间点的允许压力范围，而不是用一个全局百分比。
    /// 上下带各自额外增加3%的裕量（至少±1 Bar）以减少误报。
    /// </summary>
    /// <param name="goodCurves">已确认为合格品的历史压力曲线集合（建议至少30条）。</param>
    /// <param name="resampledLength">重采样后的目标点数，默认500点（1kHz采样约500ms曲线）。</param>
    /// <returns>
    /// (Upper, Lower)：上包络线数组和下包络线数组，长度均为 resampledLength，
    /// 用于实时与新曲线比较。
    /// </returns>
    (float[] Upper, float[] Lower) ComputeEnvelope(IReadOnlyList<CavityPressureCurve> goodCurves, int resampledLength = 500);
}
