using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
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
/// 单通道子图表ViewModel：对应示波器中一条垂直堆叠的子图（例如"C1 压力"）。
/// 每个通道拥有独立Y轴范围，但所有通道共享同比例的X时间轴，
/// 方便用户在一屏内对比不同型腔/参数在同一注塑周期中的时序变化关系。
///
/// 防闪烁策略：
///   - LineSeries 对象仅在首次发现新传感器时创建，后续不销毁不重建
///   - 使用 ObservableCollection 增量追加数据点，LiveCharts 自动差量绘制
///   - X轴固定范围 [0, maxTimeS]，杜绝自动缩放跳动
/// </summary>
public partial class ChannelChartViewModel : ObservableObject
{
    /// <summary>通道标题（叠加在图表左上角，如"C1"、"C2"）</summary>
    public string Title { get; }

    // ── 传感器数据管理 ──────────────────────────────────────────────
    // sensorKey → 数据点集合（ObservableCollection 自动触发 LiveCharts 增量更新）
    private readonly Dictionary<string, ObservableCollection<ObservablePoint>> _sensorData = new();
    private readonly Dictionary<string, SKColor> _sensorColors = new();
    private bool _seriesDirty; // 标记是否有新传感器，需要重建 Series 数组

    // ── 图表绑定属性 ────────────────────────────────────────────────
    /// <summary>图表数据系列数组（仅在新传感器加入时重建，正常运行时保持稳定）</summary>
    [ObservableProperty] private ISeries[] _series = Array.Empty<ISeries>();

    /// <summary>X轴配置（固定范围，所有通道同比例）</summary>
    [ObservableProperty] private Axis[] _xAxes;

    /// <summary>Y轴配置（各通道独立范围，最小值固定为0）</summary>
    [ObservableProperty] private Axis[] _yAxes;

    private readonly Axis _xAxis;
    private readonly Axis _yAxis;

    /// <summary>
    /// 构造通道子图表。
    /// </summary>
    /// <param name="title">通道显示名称（如"C1"）</param>
    /// <param name="yLabel">Y轴单位标签（如"Bar"）</param>
    /// <param name="maxTimeS">X轴固定最大时间（秒），等于标称周期时间</param>
    /// <param name="showXLabels">是否显示X轴刻度标签（仅最底部的通道为true）</param>
    public ChannelChartViewModel(string title, string yLabel, double maxTimeS, bool showXLabels)
    {
        Title = title;

        // X轴：固定范围 [0, maxTimeS]，统一比例，防止自动缩放导致闪烁
        // 默认密度5对应约20条竖线
        double defaultLineCount = 6 * Math.Pow(5.0, 1.3); // ≈40
        _xAxis = new Axis
        {
            MinLimit = 0,
            MaxLimit = maxTimeS,
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = showXLabels ? new SolidColorPaint(new SKColor(100, 112, 130)) : null,
            TextSize = showXLabels ? 10 : 0,
            MinStep = maxTimeS / defaultLineCount,
        };

        // Y轴：最小值固定为0，密集横向网格线
        // 不设 MinStep，由 LiveCharts 自动选择步长（通常会生成较密的网格）
        _yAxis = new Axis
        {
            MinLimit = 0,
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = new SolidColorPaint(new SKColor(100, 112, 130)),
            TextSize = 9,
        };

        XAxes = new[] { _xAxis };
        YAxes = new[] { _yAxis };
    }

    /// <summary>更新X轴最大范围值（秒），同时重新计算网格步长</summary>
    public void UpdateMaxTime(double maxTimeS) => _xAxis.MaxLimit = maxTimeS;

    /// <summary>
    /// 更新网格密度。density 范围 1~10，映射为 X 轴竖线数量 6~160。
    /// density=1 → 6条竖线（稀疏），density=5 → ~40条，density=10 → ~120条（密集）。
    /// </summary>
    public void UpdateGridDensity(double density, double maxTimeS)
    {
        // 映射: density 1→6条, 5→40条, 10→120条（指数增长更自然）
        double lineCount = 6 * Math.Pow(density, 1.3);
        lineCount = Math.Clamp(lineCount, 6, 160);
        _xAxis.MinStep = maxTimeS / lineCount;
    }

    /// <summary>设置X轴刻度标签可见性（仅最底部通道显示，其余隐藏以节省空间）</summary>
    public void SetXLabelsVisible(bool visible)
    {
        _xAxis.LabelsPaint = visible ? new SolidColorPaint(new SKColor(160, 160, 160)) : null;
        _xAxis.TextSize = visible ? 10 : 0;
    }

    /// <summary>
    /// 确保指定传感器的 LineSeries 已注册。首次发现新传感器时调用。
    /// 标记 _seriesDirty 以便在下次 UI 刷新时重建 Series 数组。
    /// 正常数据追加不触发此方法，频率极低（通常只在启动时各调用一次）。
    /// </summary>
    /// <param name="sensorKey">传感器唯一标识（如"C1"或"C1-FarGate"）</param>
    /// <param name="color">该传感器的曲线颜色</param>
    public void EnsureSensor(string sensorKey, SKColor color)
    {
        if (_sensorData.ContainsKey(sensorKey)) return;
        _sensorData[sensorKey] = new ObservableCollection<ObservablePoint>();
        _sensorColors[sensorKey] = color;
        _seriesDirty = true;
    }

    /// <summary>
    /// 若有新传感器被添加，重建 Series 数组（在UI线程调用）。
    /// 使用 AnimationsSpeed=Zero 禁用入场动画，确保曲线即时显示不闪烁。
    /// </summary>
    public void FlushSeriesIfDirty()
    {
        if (!_seriesDirty) return;
        _seriesDirty = false;

        var list = new List<ISeries>();
        foreach (var (key, points) in _sensorData)
        {
            list.Add(new LineSeries<ObservablePoint>
            {
                Values = points,                                    // 绑定到 ObservableCollection（增量更新）
                Name = key,
                Stroke = new SolidColorPaint(_sensorColors[key]) { StrokeThickness = 1.5f },
                Fill = null,
                GeometrySize = 0,                                   // 不绘制数据点标记
                LineSmoothness = 0,                                 // 折线（非曲线），还原真实波形
                AnimationsSpeed = TimeSpan.Zero,                    // 禁用动画，防止闪烁
            });
        }
        Series = list.ToArray();
    }

    /// <summary>
    /// 向指定传感器的数据集追加新采样点（必须在UI线程调用）。
    /// ObservableCollection 的 CollectionChanged 事件会自动通知 LiveCharts 增量绘制。
    /// </summary>
    /// <param name="sensorKey">传感器唯一标识</param>
    /// <param name="data">本次数据块的采样点列表 (时间ms, 压力Bar)</param>
    public void AppendPoints(string sensorKey, List<(float timeMs, double pressure)> data)
    {
        if (!_sensorData.TryGetValue(sensorKey, out var points)) return;
        foreach (var (t, p) in data)
            points.Add(new ObservablePoint(t / 1000.0, p));
    }

    /// <summary>
    /// 清空所有传感器的数据点（新注塑周期开始时调用）。
    /// 只清空数据集合内容，不销毁 LineSeries 对象本身，避免重建开销。
    /// </summary>
    public void Clear()
    {
        foreach (var pts in _sensorData.Values)
            pts.Clear();
    }
}

/// <summary>
/// 型腔KPI数据行：每个型腔对应一行，显示峰值压力、填充时间、积分面积、平衡度等关键指标。
/// 参考 Kistler CoMo 型腔平衡显示功能。
/// </summary>
public partial class CavityKpiRow : ObservableObject
{
    [ObservableProperty] private int _cavityNumber;       // 型腔编号（1、2、3...）
    [ObservableProperty] private double _peakPressure;    // 峰值压力（Bar）
    [ObservableProperty] private double _fillTimeMs;      // 填充时间（毫秒）
    [ObservableProperty] private double _areaUnderCurve;  // 总曲线下面积（Bar·ms）
    [ObservableProperty] private double _fillPhaseAuc;    // 填充阶段积分面积（Bar·ms）
    [ObservableProperty] private double _packingPhaseAuc; // 保压阶段积分面积（Bar·ms）
    [ObservableProperty] private double _balancePct;      // 型腔平衡偏差百分比（相对均值）
    [ObservableProperty] private string _balanceStatus = "OK"; // 平衡状态：OK / 偏高 / 偏低
}

/// <summary>
/// 压力示波器ViewModel：实时接收MQTT推送的型腔压力数据，以垂直堆叠的多通道子图表展示。
///
/// 设计理念（对标 Kistler CoMo / RJG eDart 示波器视图）：
///   - 每个型腔一个独立子图表，Y轴分开，防止曲线叠加干扰
///   - 多传感器（NearGate/FarGate/Center）在同一型腔子图表内用不同颜色区分
///   - 所有子图表共享统一X时间轴，固定比例（基于标称周期时间），便于观察时序关系
///   - 使用 ObservableCollection 增量数据追加 + 稳定 Series 对象，彻底消除闪烁
///   - 每个注塑周期完成后清空所有通道，准备下一周期绘制
///
/// 数据流：模拟器/DAQ → MQTT (pressure/live) → MqttEdgeService → 本ViewModel → LiveCharts
/// </summary>
public partial class OscilloscopeViewModel : ViewModelBase
{
    private readonly MqttEdgeService _mqtt;

    // ── 型腔/传感器颜色方案 ────────────────────────────────────────
    // 每个型腔的主传感器（NearGate）使用型腔主色，额外传感器使用辅助色
    private static readonly SKColor[] CavityPrimaryColors =
    {
        new(0x00, 0xBF, 0xFF, 255), // C1: 天蓝色
        new(0xFF, 0x6B, 0x6B, 255), // C2: 珊瑚色
        new(0x51, 0xCF, 0x66, 255), // C3: 绿色
        new(0xFA, 0xB0, 0x05, 255), // C4: 琥珀色
        new(0xCC, 0x5D, 0xE8, 255), // C5: 紫色
        new(0xFF, 0x92, 0x2B, 255), // C6: 橙色
        new(0x20, 0xC9, 0x97, 255), // C7: 青色
        new(0xF0, 0x65, 0x95, 255), // C8: 粉色
    };

    // 同一型腔内多传感器的辅助色（降低透明度以区分主/副传感器）
    private static readonly byte[] SensorAlphaLevels = { 255, 180, 140, 110 };

    // 机器参数通道颜色方案：每种参数一个固定颜色
    private static readonly Dictionary<string, (SKColor Color, string Label)> MachineParamStyles = new()
    {
        ["InjPressure"] = (new SKColor(0xFF, 0xD7, 0x00, 255), "注射压力"),  // 金黄色
        ["InjSpeed"]    = (new SKColor(0xE7, 0x4C, 0x3C, 255), "注射速度"),  // 红色
        ["ScrewPos"]    = (new SKColor(0x95, 0xA5, 0xA6, 255), "螺杆位置"),  // 灰色
    };

    /// <summary>当前正在显示的周期ID，检测新周期时清空所有通道</summary>
    private long _currentCycleId = -1;

    /// <summary>
    /// X轴最大时间（秒），用户可调节。固定比例防止自动缩放导致闪烁，
    /// 但允许用户根据不同模具的周期时间手动设置合适的显示范围。
    /// </summary>
    [ObservableProperty] private double _timeAxisMaxS = 30.0;

    /// <summary>
    /// 网格密度（1=最稀疏 ~ 10=最密集），用户可通过滑块实时调节。
    /// 值越大，X轴和Y轴的网格线越多。默认5为中等密度。
    /// </summary>
    [ObservableProperty] private double _gridDensity = 5.0;

    // ── 通道管理 ────────────────────────────────────────────────────
    // machineId → cavityNum → ChannelChartViewModel（缓存已创建的通道，切换机器时复用）
    private readonly Dictionary<string, Dictionary<int, ChannelChartViewModel>> _channelCache = new();

    // 机器参数通道缓存：machineId → paramName → ChannelChartViewModel
    private readonly Dictionary<string, Dictionary<string, ChannelChartViewModel>> _machineParamCache = new();

    /// <summary>当前机器的型腔通道集合，绑定到 ItemsControl 实现垂直堆叠显示</summary>
    [ObservableProperty] private ObservableCollection<ChannelChartViewModel> _cavityChannels = new();

    // ── UI绑定属性 ──────────────────────────────────────────────────
    [ObservableProperty] private string _selectedMachine = "IMM-001";   // 当前选中的机器ID
    [ObservableProperty] private string _qualityResult = "—";           // 质量判定结果文字
    [ObservableProperty] private string _qualityColor = "#95A5A6";      // 质量指示颜色（Hex）
    [ObservableProperty] private ObservableCollection<CavityKpiRow> _cavityKpis = new(); // 型腔KPI表格
    [ObservableProperty] private string _phaseText = "";                // 当前注塑阶段文字

    /// <summary>
    /// 构造函数：订阅MQTT实时压力流和周期完成事件。
    /// </summary>
    public OscilloscopeViewModel(MqttEdgeService mqtt)
    {
        _mqtt = mqtt;
        _mqtt.PressureReceived += OnPressureReceived;
        _mqtt.MachineParamReceived += OnMachineParamReceived;
        _mqtt.CycleCompleted += OnCycleCompleted;

        // 为每台机器预创建通道缓存字典（机台列表由 MainWindowViewModel 统一管理）
        foreach (var m in new[] { "IMM-001", "IMM-002", "IMM-003" })
        {
            _channelCache[m] = new Dictionary<int, ChannelChartViewModel>();
            _machineParamCache[m] = new Dictionary<string, ChannelChartViewModel>();
        }
    }

    /// <summary>切换选中机器时重置周期状态并刷新通道列表</summary>
    partial void OnSelectedMachineChanged(string value)
    {
        _currentCycleId = -1;
        RebuildChannelList();
    }

    /// <summary>用户调整网格密度时，同步更新所有通道的网格步长</summary>
    partial void OnGridDensityChanged(double value)
    {
        foreach (var ch in CavityChannels)
            ch.UpdateGridDensity(value, TimeAxisMaxS);
    }

    /// <summary>用户调整X轴时间范围时，同步更新所有通道的X轴上限</summary>
    partial void OnTimeAxisMaxSChanged(double value)
    {
        foreach (var ch in CavityChannels)
            ch.UpdateMaxTime(value);
    }

    /// <summary>
    /// 获取或创建指定机器/型腔的通道图表ViewModel。
    /// 首次收到某型腔数据时自动创建，后续复用同一对象（保持 Series 稳定不闪烁）。
    /// </summary>
    /// <param name="machineId">机器ID</param>
    /// <param name="cavityNum">型腔编号（从1开始）</param>
    /// <returns>该型腔对应的通道图表ViewModel</returns>
    private ChannelChartViewModel GetOrCreateChannel(string machineId, int cavityNum)
    {
        if (!_channelCache.ContainsKey(machineId))
            _channelCache[machineId] = new Dictionary<int, ChannelChartViewModel>();

        var mc = _channelCache[machineId];
        if (!mc.ContainsKey(cavityNum))
        {
            // 创建新通道：默认不显示X轴标签，后续由 RebuildChannelList 设置最后一个为可见
            mc[cavityNum] = new ChannelChartViewModel($"C{cavityNum}", "Bar", TimeAxisMaxS, showXLabels: false);

            // 如果是当前选中的机器，触发通道列表刷新
            if (machineId == SelectedMachine)
                Dispatcher.UIThread.InvokeAsync(RebuildChannelList);
        }
        return mc[cavityNum];
    }

    /// <summary>
    /// 重建当前机器的通道列表：按型腔编号排序，仅最底部通道显示X轴刻度。
    /// 在发现新型腔或切换机器时调用。
    /// </summary>
    /// <summary>
    /// 重建当前机器的完整通道列表：
    ///   1. 型腔压力通道（按编号排序，每个型腔一个子图表）
    ///   2. 机器参数通道（注射压力、注射速度等，排在型腔之后）
    /// 仅最底部通道显示X轴刻度标签，其余隐藏以节省垂直空间。
    /// </summary>
    private void RebuildChannelList()
    {
        var allChannels = new List<ChannelChartViewModel>();

        // 型腔压力通道（按型腔编号排序）
        if (_channelCache.TryGetValue(SelectedMachine, out var mc))
            allChannels.AddRange(mc.OrderBy(kv => kv.Key).Select(kv => kv.Value));

        // 机器参数通道（注射压力、注射速度等，按固定顺序排列在型腔之后）
        if (_machineParamCache.TryGetValue(SelectedMachine, out var mpc))
        {
            var paramOrder = new[] { "InjPressure", "InjSpeed", "ScrewPos" };
            foreach (var pn in paramOrder)
                if (mpc.TryGetValue(pn, out var ch)) allChannels.Add(ch);
            // 其它未预定义顺序的参数
            foreach (var (pn, ch) in mpc.OrderBy(kv => kv.Key))
                if (!paramOrder.Contains(pn)) allChannels.Add(ch);
        }

        if (allChannels.Count == 0)
        {
            CavityChannels = new ObservableCollection<ChannelChartViewModel>();
            return;
        }

        // 设置X轴标签可见性：仅最底部通道显示刻度数字
        for (int i = 0; i < allChannels.Count; i++)
        {
            allChannels[i].UpdateMaxTime(TimeAxisMaxS);
            allChannels[i].SetXLabelsVisible(i == allChannels.Count - 1);
        }

        CavityChannels = new ObservableCollection<ChannelChartViewModel>(allChannels);
    }

    /// <summary>
    /// 清空指定机器的所有通道数据（型腔压力 + 机器参数），在新周期开始时调用。
    /// 必须在 UI 线程调用（操作 ObservableCollection）。
    /// </summary>
    private void ClearAllChannels(string machineId)
    {
        if (_channelCache.TryGetValue(machineId, out var cavityChannels))
            foreach (var ch in cavityChannels.Values) ch.Clear();
        if (_machineParamCache.TryGetValue(machineId, out var machineChannels))
            foreach (var ch in machineChannels.Values) ch.Clear();
    }

    /// <summary>
    /// 获取或创建指定机器/参数的机器参数通道。
    /// </summary>
    private ChannelChartViewModel GetOrCreateMachineParamChannel(string machineId, string paramName, string unit)
    {
        if (!_machineParamCache.ContainsKey(machineId))
            _machineParamCache[machineId] = new Dictionary<string, ChannelChartViewModel>();

        var mc = _machineParamCache[machineId];
        if (!mc.ContainsKey(paramName))
        {
            var (color, label) = MachineParamStyles.GetValueOrDefault(paramName, (new SKColor(0xAA, 0xAA, 0xAA, 255), paramName));
            mc[paramName] = new ChannelChartViewModel(label, unit, TimeAxisMaxS, showXLabels: false);

            if (machineId == SelectedMachine)
                Dispatcher.UIThread.InvokeAsync(RebuildChannelList);
        }
        return mc[paramName];
    }

    /// <summary>
    /// 收到机器级工艺参数实时数据块时的回调（注射压力、注射速度等）。
    /// 处理逻辑与型腔压力相同：新周期清空 → 确保通道 → 增量追加数据点。
    /// </summary>
    private void OnMachineParamReceived(string machineId, MachineLivePayload payload)
    {
        if (machineId != SelectedMachine) return;

        // 新周期检测：CycleId变化 → 清空所有通道（型腔 + 机器参数）
        if (payload.CycleId != _currentCycleId)
        {
            _currentCycleId = payload.CycleId;
            Dispatcher.UIThread.InvokeAsync(() => ClearAllChannels(machineId));
        }

        var channel = GetOrCreateMachineParamChannel(machineId, payload.ParameterName, payload.Unit);

        var (paramColor, _) = MachineParamStyles.GetValueOrDefault(payload.ParameterName, (new SKColor(0xAA, 0xAA, 0xAA, 255), payload.ParameterName));
        channel.EnsureSensor(payload.ParameterName, paramColor);

        var dataPoints = new List<(float, double)>(payload.Values.Length);
        bool hasTime = payload.TimeOffsets.Length == payload.Values.Length;
        for (int i = 0; i < payload.Values.Length; i++)
        {
            float timeMs = hasTime ? payload.TimeOffsets[i] : i * 10f;
            dataPoints.Add((timeMs, payload.Values[i]));
        }

        Dispatcher.UIThread.InvokeAsync(() =>
        {
            channel.FlushSeriesIfDirty();
            channel.AppendPoints(payload.ParameterName, dataPoints);
        });
    }

    /// <summary>
    /// 收到MQTT实时压力数据块时的核心回调。
    /// 每100ms收到一个数据块（含10个采样点），将其增量追加到对应型腔通道的 ObservableCollection。
    /// ObservableCollection 的 CollectionChanged 事件自动触发 LiveCharts 差量重绘，避免闪烁。
    ///
    /// 新周期检测逻辑：CycleId 变化时清空所有通道数据，开始绘制新周期曲线。
    /// </summary>
    private void OnPressureReceived(string machineId, PressureLivePayload payload)
    {
        // 只处理当前选中机器的数据
        if (machineId != SelectedMachine) return;

        // ── 新周期检测：CycleId变化 → 清空所有通道（型腔 + 机器参数）准备下一周期 ──
        if (payload.CycleId != _currentCycleId)
        {
            _currentCycleId = payload.CycleId;
            Dispatcher.UIThread.InvokeAsync(() => ClearAllChannels(machineId));
        }

        // ── 获取/创建该型腔的通道 ──
        var channel = GetOrCreateChannel(machineId, payload.Cavity);

        // ── 传感器标识 & 颜色 ──
        // 单传感器简化为"C1"，多传感器显示为"C1-FarGate"等
        string sensorKey = payload.SensorIndex <= 1 && payload.SensorPosition == "NearGate"
            ? $"C{payload.Cavity}"
            : $"C{payload.Cavity}-{payload.SensorPosition}";

        int cavIdx = Math.Max(0, (payload.Cavity - 1) % CavityPrimaryColors.Length);
        var baseColor = CavityPrimaryColors[cavIdx];
        byte alpha = SensorAlphaLevels[Math.Min(payload.SensorIndex - 1, SensorAlphaLevels.Length - 1)];
        var color = new SKColor(baseColor.Red, baseColor.Green, baseColor.Blue, alpha);

        channel.EnsureSensor(sensorKey, color);

        // ── 提取本块的 (时间ms, 压力Bar) 数据点 ──
        var dataPoints = new List<(float, double)>(payload.Pressures.Length);
        bool hasTime = payload.TimeOffsets.Length == payload.Pressures.Length;
        for (int i = 0; i < payload.Pressures.Length; i++)
        {
            float timeMs = hasTime ? payload.TimeOffsets[i] : i * 10f;
            dataPoints.Add((timeMs, payload.Pressures[i]));
        }

        // ── 在UI线程追加数据点并刷新 Series（如有新传感器）──
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            channel.FlushSeriesIfDirty();
            channel.AppendPoints(sensorKey, dataPoints);
        });

        // ── 更新注塑阶段文字 ──
        if (!string.IsNullOrEmpty(payload.Phase))
            PhaseText = payload.Phase;
    }

    /// <summary>
    /// 周期完成回调：更新质量判定结果和型腔KPI指标表。
    /// 从 CycleRecord 中提取每个型腔的峰值压力、填充时间、积分面积、平衡偏差等KPI。
    /// </summary>
    private void OnCycleCompleted(string machineId, CycleRecord record)
    {
        if (machineId != SelectedMachine) return;

        Dispatcher.UIThread.InvokeAsync(() =>
        {
            // 更新质量指示
            QualityResult = record.QualityResult;
            QualityColor = record.QualityColor;

            // 计算型腔平衡指标
            var features = record.CavityFeatures;
            double meanPeak = features.Count > 0 ? features.Average(f => f.PeakPressureBar) : 0.0;

            CavityKpis.Clear();
            foreach (var f in features)
            {
                double balPct = meanPeak > 0.01 ? (f.PeakPressureBar - meanPeak) / meanPeak * 100.0 : 0.0;
                CavityKpis.Add(new CavityKpiRow
                {
                    CavityNumber    = f.CavityNumber,
                    PeakPressure    = Math.Round(f.PeakPressureBar, 1),
                    FillTimeMs      = Math.Round(f.FillTimeMs, 1),
                    AreaUnderCurve  = Math.Round(f.AreaUnderCurveBarMs, 0),
                    FillPhaseAuc    = Math.Round(f.FillPhaseAucBarMs, 0),
                    PackingPhaseAuc = Math.Round(f.PackingPhaseAucBarMs, 0),
                    BalancePct      = Math.Round(balPct, 1),
                    BalanceStatus   = Math.Abs(balPct) < 3.0 ? "OK" : balPct > 0 ? "偏高" : "偏低"
                });
            }
        });
    }
}
