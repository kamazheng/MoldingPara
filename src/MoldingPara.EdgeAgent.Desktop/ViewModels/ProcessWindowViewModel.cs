using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.EdgeAgent.Desktop.Services;
using MoldingPara.Shared.Messages;
using SkiaSharp;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 偏差记录行模型，显示在偏差表格中。
/// 每行对应一个周期的偏差计算结果：周期号、最大偏差%、平均偏差%、状态（OK/超限）。
/// </summary>
public partial class DeviationRow : ObservableObject
{
    [ObservableProperty] private int _cycleNumber;
    [ObservableProperty] private double _maxDeviationPct;
    [ObservableProperty] private double _avgDeviationPct;
    [ObservableProperty] private string _status = "OK";
}

/// <summary>
/// 过程窗口标签页的视图模型。
/// 对标 Kistler CoMo / RJG eDart 的过程窗口功能：
///   - 捕获参考曲线 → 设置容差带(±N%) → 实时曲线与参考对比 → 超限报警
///   - 关键相位标注：Fill End（绿点）、Peak（黄菱形）、Gate Seal（橙点）
///
/// 防闪烁设计：
///   - Series 数组只在捕获参考曲线或重置容差时重建
///   - 实时曲线使用 ObservableCollection 增量追加数据点
///   - 参考曲线和容差带是静态的，不随实时数据变化
///   - 相位标注使用独立的 ScatterSeries，通过清空/追加 Values 更新
/// </summary>
public partial class ProcessWindowViewModel : ViewModelBase
{
    private readonly MqttEdgeService _mqtt;
    private double[]? _referenceCurve;       // 参考曲线的压力值数组
    private float[]? _refTimeMs;             // 参考曲线对应的时间轴（毫秒）
    private double[]? _currentCurve;         // 当前周期的压力值数组（完整）
    private const int MaxDeviations = 5;     // 最多显示最近5次偏差记录

    // 块数据累积缓冲区：存储 (时间ms, 压力Bar) 元组
    private readonly List<(float timeMs, double pressure)> _curveBuffer = new();
    private long _currentCycleId = -1;
    private int _chunkCounter;           // 块计数器，用于节流相位标注更新

    // ── 稳定 Series 对象（创建后不销毁，只更新内部数据）────────────────────────
    // 实时曲线的数据点集合（增量追加，新周期清空）
    private readonly ObservableCollection<ObservablePoint> _livePoints = new();
    // 参考曲线数据点（捕获时一次性设置）
    private readonly ObservableCollection<ObservablePoint> _refPoints = new();
    // 容差带上限/下限数据点（捕获或调整容差时设置）
    private readonly ObservableCollection<ObservablePoint> _upperBandPoints = new();
    private readonly ObservableCollection<ObservablePoint> _lowerBandPoints = new();
    // 相位标注点（峰值、填充结束、浇口冻结）
    private readonly ObservableCollection<ObservablePoint> _peakMarker = new();
    private readonly ObservableCollection<ObservablePoint> _fillEndMarker = new();
    private readonly ObservableCollection<ObservablePoint> _gateSealMarker = new();

    // 是否已经初始化过 Series 数组（只初始化一次）
    private bool _seriesInitialized;

    /// <summary>当前选中的机台ID，用于过滤压力数据</summary>
    [ObservableProperty] private string _selectedMachine = "IMM-001";


    /// <summary>容差百分比（±N%），用户可通过 Slider 调节，范围 1~20</summary>
    [ObservableProperty] private double _tolerancePct = 5.0;
    partial void OnTolerancePctChanged(double value) => UpdateToleranceBands();

    /// <summary>切换机台时清空当前实时曲线和缓冲区，保留参考曲线</summary>
    partial void OnSelectedMachineChanged(string value)
    {
        _currentCycleId = -1;
        _chunkCounter = 0;
        lock (_curveBuffer) _curveBuffer.Clear();
        _currentCurve = null;
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            _livePoints.Clear();
            _peakMarker.Clear();
            _fillEndMarker.Clear();
            _gateSealMarker.Clear();
            PhaseText = string.Empty;
            StatusText = HasReference ? $"参考曲线 ({_referenceCurve!.Length} 点，±{TolerancePct:F0}% 容差)" : "无参考曲线";
        });
    }

    /// <summary>相位标注文字：Fill End / Peak / Gate Seal 的时间和数值</summary>
    [ObservableProperty] private string _phaseText = string.Empty;

    /// <summary>LiveChartsCore 图表系列数组（稳定对象，只初始化一次）</summary>
    [ObservableProperty] private ISeries[] _series = Array.Empty<ISeries>();

    /// <summary>X轴配置（暗色网格线，与整体主题统一）</summary>
    public Axis[] XAxes { get; } = new[]
    {
        new Axis
        {
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = new SolidColorPaint(new SKColor(100, 112, 130)),
            TextSize = 10,
        }
    };

    /// <summary>Y轴配置（暗色网格线，最小值0）</summary>
    public Axis[] YAxes { get; } = new[]
    {
        new Axis
        {
            MinLimit = 0,
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = new SolidColorPaint(new SKColor(100, 112, 130)),
            TextSize = 10,
        }
    };

    /// <summary>是否已设置参考曲线</summary>
    [ObservableProperty] private bool _hasReference;

    /// <summary>状态提示文字</summary>
    [ObservableProperty] private string _statusText = "无参考曲线";

    /// <summary>最近偏差记录列表</summary>
    [ObservableProperty] private ObservableCollection<DeviationRow> _deviations = new();

    /// <summary>过程窗口超限时触发，通知报警日志</summary>
    public event Action<string, string>? ProcessAlarmRaised;

    public ProcessWindowViewModel(MqttEdgeService mqtt)
    {
        _mqtt = mqtt;
        _mqtt.PressureReceived += OnPressureReceived;
        _mqtt.CycleCompleted += OnCycleCompleted;
        InitSeries();
    }

    /// <summary>
    /// 初始化稳定的 Series 对象数组。创建后永不销毁，只更新内部 Values 的数据点。
    /// 这是防闪烁的关键：LiveChartsCore 在 ISeries[] 引用不变时只做增量渲染。
    /// </summary>
    private void InitSeries()
    {
        if (_seriesInitialized) return;
        _seriesInitialized = true;

        Series = new ISeries[]
        {
            // [0] 参考曲线（金黄色实线）
            new LineSeries<ObservablePoint>
            {
                Values = _refPoints,
                Name = "Ref",
                Stroke = new SolidColorPaint(new SKColor(0xFF, 0xD7, 0x00, 220)) { StrokeThickness = 2f },
                Fill = null,
                GeometrySize = 0,
                LineSmoothness = 0,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [1] 容差上限带（半透明金黄）
            new LineSeries<ObservablePoint>
            {
                Values = _upperBandPoints,
                Name = "+Tol",
                Stroke = new SolidColorPaint(new SKColor(0xFF, 0xD7, 0x00, 80)) { StrokeThickness = 1f },
                Fill = new SolidColorPaint(new SKColor(0xFF, 0xD7, 0x00, 25)),
                GeometrySize = 0,
                LineSmoothness = 0,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [2] 容差下限带（半透明金黄线，无填充）
            new LineSeries<ObservablePoint>
            {
                Values = _lowerBandPoints,
                Name = "-Tol",
                Stroke = new SolidColorPaint(new SKColor(0xFF, 0xD7, 0x00, 80)) { StrokeThickness = 1f },
                Fill = null,
                GeometrySize = 0,
                LineSmoothness = 0,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [3] 实时曲线（天蓝色实线）
            new LineSeries<ObservablePoint>
            {
                Values = _livePoints,
                Name = "Live",
                Stroke = new SolidColorPaint(new SKColor(0x00, 0xBF, 0xFF, 255)) { StrokeThickness = 2.5f },
                Fill = null,
                GeometrySize = 0,
                LineSmoothness = 0,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [4] 峰值标记（黄色菱形）
            new ScatterSeries<ObservablePoint>
            {
                Values = _peakMarker,
                Name = "Peak",
                Fill = new SolidColorPaint(new SKColor(0xFF, 0xD7, 0x00, 255)),
                Stroke = null,
                GeometrySize = 12,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [5] 填充结束标记（绿色圆点）
            new ScatterSeries<ObservablePoint>
            {
                Values = _fillEndMarker,
                Name = "Fill End",
                Fill = new SolidColorPaint(new SKColor(0x27, 0xAE, 0x60, 220)),
                Stroke = null,
                GeometrySize = 10,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [6] 浇口冻结标记（橙色圆点）
            new ScatterSeries<ObservablePoint>
            {
                Values = _gateSealMarker,
                Name = "Gate Seal",
                Fill = new SolidColorPaint(new SKColor(0xE6, 0x7E, 0x22, 220)),
                Stroke = null,
                GeometrySize = 10,
                AnimationsSpeed = TimeSpan.Zero
            }
        };
    }

    /// <summary>
    /// 收到MQTT实时压力数据时的回调。增量追加到实时曲线，新周期开始时清空。
    /// 只监听第一个型腔的 NearGate 传感器数据（过程窗口关注单一型腔代表曲线）。
    /// </summary>
    private void OnPressureReceived(string machineId, PressureLivePayload payload)
    {
        // 只处理当前选中机台的数据，且只取第一个型腔的主传感器
        if (machineId != SelectedMachine) return;
        if (payload.Cavity != 1 || payload.SensorIndex != 1) return;

        // 新周期开始：清空实时曲线和缓冲区
        if (payload.CycleId != _currentCycleId)
        {
            _currentCycleId = payload.CycleId;
            _chunkCounter = 0;
            lock (_curveBuffer) _curveBuffer.Clear();
            Dispatcher.UIThread.InvokeAsync(() =>
            {
                _livePoints.Clear();
                _peakMarker.Clear();
                _fillEndMarker.Clear();
                _gateSealMarker.Clear();
                PhaseText = string.Empty;
            });
        }

        // 累积缓冲区数据
        lock (_curveBuffer)
        {
            bool hasTimeOffsets = payload.TimeOffsets.Length == payload.Pressures.Length;
            for (int i = 0; i < payload.Pressures.Length; i++)
            {
                float timeMs = hasTimeOffsets ? payload.TimeOffsets[i] : (_curveBuffer.Count + i) * 10f;
                _curveBuffer.Add((timeMs, payload.Pressures[i]));
            }
        }

        // 提取纯压力数组供周期完成时偏差计算使用
        lock (_curveBuffer) _currentCurve = _curveBuffer.Select(p => p.pressure).ToArray();

        _chunkCounter++;

        // 增量追加新到的数据点到实时曲线（不重建 Series）
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            bool hasTimeOffsets = payload.TimeOffsets.Length == payload.Pressures.Length;
            for (int i = 0; i < payload.Pressures.Length; i++)
            {
                float timeMs = hasTimeOffsets ? payload.TimeOffsets[i] : (_livePoints.Count + i) * 10f;
                _livePoints.Add(new ObservablePoint(timeMs / 1000.0, payload.Pressures[i]));
            }

            // 每5个块（~500ms）更新一次相位标注，减少CPU开销
            if (_chunkCounter % 5 == 0)
                UpdatePhaseMarkers();
        });
    }

    /// <summary>
    /// 更新相位标注点（Peak、Fill End、Gate Seal）。
    /// 通过清空再添加单点的方式更新标记位置，不重建 Series。
    /// </summary>
    private void UpdatePhaseMarkers()
    {
        if (_livePoints.Count < 10) return;

        // 找峰值
        double peak = 0;
        int peakIdx = 0;
        for (int i = 0; i < _livePoints.Count; i++)
        {
            var y = _livePoints[i].Y ?? 0;
            if (y > peak) { peak = y; peakIdx = i; }
        }

        if (peak < 0.1) return;

        // 填充结束点：峰值前最后一个低于50%峰值的点
        int fillEndIdx = peakIdx;
        for (int i = peakIdx - 1; i >= 0; i--)
        {
            if ((_livePoints[i].Y ?? 0) < peak * 0.5) { fillEndIdx = i; break; }
        }

        // 浇口冻结点：峰值后第一个降至70%峰值的点
        int gateSealIdx = _livePoints.Count - 1;
        for (int i = peakIdx + 1; i < _livePoints.Count; i++)
        {
            if ((_livePoints[i].Y ?? 0) < peak * 0.70) { gateSealIdx = i; break; }
        }

        double peakTimeS = _livePoints[peakIdx].X ?? 0;
        double fillEndTimeS = _livePoints[fillEndIdx].X ?? 0;
        double gateSealTimeS = _livePoints[gateSealIdx].X ?? 0;

        PhaseText = $"Fill End: {fillEndTimeS:F2}s  |  Peak: {peakTimeS:F2}s ({peak:F0} Bar)  |  Gate Seal: {gateSealTimeS:F2}s";

        // 更新标记点（清空再添加，避免重建 Series 对象）
        _peakMarker.Clear();
        _peakMarker.Add(new ObservablePoint(peakTimeS, peak));

        _fillEndMarker.Clear();
        _fillEndMarker.Add(new ObservablePoint(fillEndTimeS, _livePoints[fillEndIdx].Y ?? 0));

        _gateSealMarker.Clear();
        _gateSealMarker.Add(new ObservablePoint(gateSealTimeS, _livePoints[gateSealIdx].Y ?? 0));
    }

    /// <summary>
    /// 周期完成时计算偏差并添加到偏差表格。
    /// </summary>
    private void OnCycleCompleted(string machineId, CycleRecord record)
    {
        if (_referenceCurve == null || _currentCurve == null) return;

        var ref_ = _referenceCurve;
        var cur = _currentCurve;
        int n = Math.Min(ref_.Length, cur.Length);
        if (n == 0) return;

        double maxDev = 0, sumDev = 0;
        for (int i = 0; i < n; i++)
        {
            double refVal = Math.Abs(ref_[i]) < 1e-6 ? 1 : ref_[i];
            double d = Math.Abs((cur[i] - ref_[i]) / refVal) * 100.0;
            if (d > maxDev) maxDev = d;
            sumDev += d;
        }

        var row = new DeviationRow
        {
            CycleNumber = record.CycleNumber,
            MaxDeviationPct = Math.Round(maxDev, 2),
            AvgDeviationPct = Math.Round(sumDev / n, 2),
            Status = maxDev > TolerancePct ? "超限" : "OK"
        };

        Dispatcher.UIThread.InvokeAsync(() =>
        {
            Deviations.Insert(0, row);
            while (Deviations.Count > MaxDeviations)
                Deviations.RemoveAt(Deviations.Count - 1);
        });

        if (row.Status == "超限")
            ProcessAlarmRaised?.Invoke(machineId,
                $"过程窗口超限  周期#{record.CycleNumber}  最大偏差={row.MaxDeviationPct:F1}%  容差±{TolerancePct:F0}%");
    }

    /// <summary>
    /// 捕获当前实时曲线作为参考曲线。设置参考曲线和容差带数据点。
    /// </summary>
    [RelayCommand]
    private void CaptureReference()
    {
        if (_currentCurve == null || _currentCurve.Length == 0)
        {
            StatusText = "无当前曲线可捕获";
            return;
        }
        _referenceCurve = (double[])_currentCurve.Clone();
        lock (_curveBuffer) _refTimeMs = _curveBuffer.Select(p => p.timeMs).ToArray();
        HasReference = true;
        StatusText = $"参考曲线已设置 ({_referenceCurve.Length} 点，±{TolerancePct:F0}% 容差)";

        // 一次性填充参考曲线数据点
        _refPoints.Clear();
        for (int i = 0; i < _referenceCurve.Length; i++)
        {
            double timeS = i < _refTimeMs.Length ? _refTimeMs[i] / 1000.0 : i * 0.01;
            _refPoints.Add(new ObservablePoint(timeS, _referenceCurve[i]));
        }

        // 计算并设置容差带
        UpdateToleranceBands();
    }

    /// <summary>
    /// 根据当前容差百分比重新计算容差带数据点。
    /// 在用户调整 Slider 时调用，只更新容差带数据而不重建 Series。
    /// </summary>
    private void UpdateToleranceBands()
    {
        if (_referenceCurve == null || _refTimeMs == null) return;

        Dispatcher.UIThread.InvokeAsync(() =>
        {
            _upperBandPoints.Clear();
            _lowerBandPoints.Clear();
            double factor = TolerancePct / 100.0;
            for (int i = 0; i < _referenceCurve.Length; i++)
            {
                double timeS = i < _refTimeMs.Length ? _refTimeMs[i] / 1000.0 : i * 0.01;
                _upperBandPoints.Add(new ObservablePoint(timeS, _referenceCurve[i] * (1 + factor)));
                _lowerBandPoints.Add(new ObservablePoint(timeS, _referenceCurve[i] * (1 - factor)));
            }
            StatusText = $"参考曲线 ({_referenceCurve.Length} 点，±{TolerancePct:F0}% 容差)";
        });
    }
}
