using CommunityToolkit.Mvvm.ComponentModel;

namespace MoldingPara.EdgeAgent.Desktop.Models;

/// <summary>
/// 单个SPC参数的完整配置，控制该参数的统计规则、采样策略和报警行为。
/// 每个工艺参数（如注射压力）拥有独立的 SpcConfig，允许不同参数使用不同灵敏度。
///
/// 西电规则（Western Electric Rules）说明：
///   Rule 1 — 单点超出 3σ 控制限（最基本的失控信号）
///   Rule 2 — 连续9点在均值同侧（过程中心偏移）
///   Rule 3 — 连续6点递增或递减（趋势性漂移）
///   Rule 4 — 连续14点交替上下（过度调整或混料）
///   Rule 5 — 连续2/3个点超出 2σ（大偏差聚集）
///   Rule 6 — 连续4/5个点超出 1σ（小偏差聚集）
///   Rule 7 — 连续15点在 1σ 范围内（分层/测量分辨率不足）
///   Rule 8 — 连续8点在 1σ 之外（混合分布）
/// </summary>
public partial class SpcConfig : ObservableObject
{
    // ── 西电规则开关 ─────────────────────────────────────────────
    /// <summary>Rule 1：单点超出控制限（默认开启，最基本的检测）</summary>
    [ObservableProperty] private bool _rule1Enabled = true;

    /// <summary>Rule 2：连续9点在均值同侧（默认开启，检测偏移）</summary>
    [ObservableProperty] private bool _rule2Enabled = true;

    /// <summary>Rule 3：连续6点递增或递减（默认开启，检测趋势）</summary>
    [ObservableProperty] private bool _rule3Enabled = true;

    /// <summary>Rule 4：连续14点交替上下（默认关闭，误报率较高）</summary>
    [ObservableProperty] private bool _rule4Enabled;

    /// <summary>Rule 5：连续2/3个点超出 2σ（默认关闭）</summary>
    [ObservableProperty] private bool _rule5Enabled;

    /// <summary>Rule 6：连续4/5个点超出 1σ（默认关闭）</summary>
    [ObservableProperty] private bool _rule6Enabled;

    /// <summary>Rule 7：连续15点在 1σ 内（默认关闭，检测分层）</summary>
    [ObservableProperty] private bool _rule7Enabled;

    /// <summary>Rule 8：连续8点在 1σ 外（默认关闭，检测混合分布）</summary>
    [ObservableProperty] private bool _rule8Enabled;

    // ── 控制限参数 ──────────────────────────────────────────────
    /// <summary>控制限倍数（默认3σ，可选2σ/3σ）</summary>
    [ObservableProperty] private double _controlLimitSigma = 3.0;

    /// <summary>警告限倍数（默认2σ）</summary>
    [ObservableProperty] private double _warningLimitSigma = 2.0;

    // ── 采样参数 ────────────────────────────────────────────────
    /// <summary>滚动样本窗口大小（保留最近N个样本用于计算，默认30）</summary>
    [ObservableProperty] private int _sampleWindowSize = 30;

    /// <summary>最小样本数（低于此数不计算控制限，默认5）</summary>
    [ObservableProperty] private int _minSampleCount = 5;

    // ── 过程能力 ────────────────────────────────────────────────
    /// <summary>是否显示 Cp/Cpk 过程能力指数</summary>
    [ObservableProperty] private bool _showCpk = true;

    /// <summary>Cpk 目标值（低于此值标红警告，默认1.33）</summary>
    [ObservableProperty] private double _cpkTarget = 1.33;

    /// <summary>规格下限（LSL），从激活配置读取，用于计算 Cp/Cpk</summary>
    [ObservableProperty] private double _specLsl = double.NaN;

    /// <summary>规格上限（USL），从激活配置读取，用于计算 Cp/Cpk</summary>
    [ObservableProperty] private double _specUsl = double.NaN;

    // ── 报警联动 ────────────────────────────────────────────────
    /// <summary>违规时是否触发报警</summary>
    [ObservableProperty] private bool _alarmEnabled = true;

    /// <summary>连续违规多少次后才触发报警（默认1=立即触发）</summary>
    [ObservableProperty] private int _alarmConsecutiveCount = 1;
}
