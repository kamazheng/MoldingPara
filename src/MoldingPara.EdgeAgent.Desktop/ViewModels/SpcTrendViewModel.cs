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
using SkiaSharp;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 西电规则违规记录，描述一次具体的规则触发事件。
/// </summary>
public class SpcViolation
{
    /// <summary>触发的规则编号（1~8）</summary>
    public int RuleNumber { get; init; }

    /// <summary>规则简述</summary>
    public string Description { get; init; } = "";

    /// <summary>违规发生的样本索引</summary>
    public int SampleIndex { get; init; }
}

/// <summary>
/// 单个SPC参数的子图表视图模型。
/// 每个实例负责一个参数（如注射压力）的趋势图、控制限、西电规则检测、过程能力计算。
/// 使用稳定的 Series 对象 + ObservableCollection 防闪烁。
/// </summary>
public partial class SpcParamChartViewModel : ObservableObject
{
    /// <summary>参数显示名称（如"注射压力"）</summary>
    public string ParamName { get; }

    /// <summary>参数单位（如"Bar"）</summary>
    public string Unit { get; }

    /// <summary>数值格式化字符串（如"F1"保留1位小数）</summary>
    public string Format { get; }

    /// <summary>从CycleRecord提取此参数值的函数</summary>
    private readonly Func<CycleRecord, double> _extractor;

    /// <summary>SPC配置（控制规则、采样参数、过程能力等）</summary>
    [ObservableProperty] private SpcConfig _config = new();

    /// <summary>设置面板是否展开</summary>
    [ObservableProperty] private bool _isSettingsOpen;

    // 各机台的滚动历史数据：machineId → Queue<double>
    private readonly Dictionary<string, Queue<double>> _history = new();

    // 稳定的数据集合（不重建 Series）
    private readonly ObservableCollection<ObservablePoint> _dataPoints = new();
    private readonly ObservableCollection<ObservablePoint> _meanLine = new();
    private readonly ObservableCollection<ObservablePoint> _uclLine = new();
    private readonly ObservableCollection<ObservablePoint> _lclLine = new();
    private readonly ObservableCollection<ObservablePoint> _warnUclLine = new();
    private readonly ObservableCollection<ObservablePoint> _warnLclLine = new();

    /// <summary>图表系列数组（只初始化一次）</summary>
    [ObservableProperty] private ISeries[] _series = Array.Empty<ISeries>();

    /// <summary>σ值 + 单位文字</summary>
    [ObservableProperty] private string _sigmaText = "—";

    /// <summary>σ值颜色（绿=正常，红=越界）</summary>
    [ObservableProperty] private string _sigmaColor = "#95A5A6";

    /// <summary>统计摘要行</summary>
    [ObservableProperty] private string _statsText = "等待数据...";

    /// <summary>Cp/Cpk 显示文字</summary>
    [ObservableProperty] private string _cpkText = "";

    /// <summary>Cpk 颜色（绿=达标，红=不达标）</summary>
    [ObservableProperty] private string _cpkColor = "#95A5A6";

    /// <summary>当前活跃的违规列表文字</summary>
    [ObservableProperty] private string _violationText = "";

    /// <summary>违规文字颜色</summary>
    [ObservableProperty] private string _violationColor = "#95A5A6";

    /// <summary>X轴（暗色网格线）</summary>
    public Axis[] XAxes { get; } = new[]
    {
        new Axis
        {
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = new SolidColorPaint(new SKColor(80, 90, 105)),
            TextSize = 9,
        }
    };

    /// <summary>Y轴（暗色网格线）</summary>
    public Axis[] YAxes { get; } = new[]
    {
        new Axis
        {
            ShowSeparatorLines = true,
            SeparatorsPaint = new SolidColorPaint(new SKColor(35, 42, 55)),
            LabelsPaint = new SolidColorPaint(new SKColor(80, 90, 105)),
            TextSize = 9,
        }
    };

    /// <summary>报警事件（违规时通知外部）</summary>
    public event Action<string, string>? ViolationRaised;

    public SpcParamChartViewModel(string paramName, string unit, string format, Func<CycleRecord, double> extractor)
    {
        ParamName = paramName;
        Unit = unit;
        Format = format;
        _extractor = extractor;
        InitSeries();
    }

    /// <summary>切换设置面板展开/收起</summary>
    [RelayCommand]
    private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

    /// <summary>
    /// 初始化稳定的 Series 对象。创建后不销毁，只更新内部 Values。
    /// 包含：数据线、均值线、UCL/LCL控制限、2σ警告限。
    /// </summary>
    private void InitSeries()
    {
        Series = new ISeries[]
        {
            // [0] 数据趋势折线（天蓝色）
            new LineSeries<ObservablePoint>
            {
                Values = _dataPoints,
                Name = "数据",
                Stroke = new SolidColorPaint(new SKColor(0x00, 0xBF, 0xFF, 255)) { StrokeThickness = 1.5f },
                Fill = null,
                GeometrySize = 4,
                LineSmoothness = 0,
                AnimationsSpeed = TimeSpan.Zero
            },
            // [1] 均值参考线（绿色）
            new LineSeries<ObservablePoint>
            {
                Values = _meanLine,
                Name = "Mean",
                Stroke = new SolidColorPaint(new SKColor(0x27, 0xAE, 0x60, 200)) { StrokeThickness = 1f },
                Fill = null, GeometrySize = 0, LineSmoothness = 0, AnimationsSpeed = TimeSpan.Zero
            },
            // [2] UCL 控制上限（红色）
            new LineSeries<ObservablePoint>
            {
                Values = _uclLine,
                Name = "UCL",
                Stroke = new SolidColorPaint(new SKColor(0xE7, 0x4C, 0x3C, 180)) { StrokeThickness = 1f },
                Fill = null, GeometrySize = 0, LineSmoothness = 0, AnimationsSpeed = TimeSpan.Zero
            },
            // [3] LCL 控制下限（红色）
            new LineSeries<ObservablePoint>
            {
                Values = _lclLine,
                Name = "LCL",
                Stroke = new SolidColorPaint(new SKColor(0xE7, 0x4C, 0x3C, 180)) { StrokeThickness = 1f },
                Fill = null, GeometrySize = 0, LineSmoothness = 0, AnimationsSpeed = TimeSpan.Zero
            },
            // [4] 2σ 警告上限（橙色虚线效果：半透明）
            new LineSeries<ObservablePoint>
            {
                Values = _warnUclLine,
                Name = "+2σ",
                Stroke = new SolidColorPaint(new SKColor(0xF3, 0x9C, 0x12, 120)) { StrokeThickness = 0.8f },
                Fill = null, GeometrySize = 0, LineSmoothness = 0, AnimationsSpeed = TimeSpan.Zero
            },
            // [5] 2σ 警告下限（橙色虚线效果）
            new LineSeries<ObservablePoint>
            {
                Values = _warnLclLine,
                Name = "-2σ",
                Stroke = new SolidColorPaint(new SKColor(0xF3, 0x9C, 0x12, 120)) { StrokeThickness = 0.8f },
                Fill = null, GeometrySize = 0, LineSmoothness = 0, AnimationsSpeed = TimeSpan.Zero
            }
        };
    }

    /// <summary>
    /// 收到新周期数据时调用，将此参数的值加入对应机台的历史队列。
    /// </summary>
    public void AddSample(string machineId, CycleRecord record)
    {
        double value = _extractor(record);
        if (!_history.TryGetValue(machineId, out var q))
        {
            q = new Queue<double>();
            _history[machineId] = q;
        }
        q.Enqueue(value);
        while (q.Count > Config.SampleWindowSize) q.Dequeue();
    }

    /// <summary>
    /// 根据指定机台的历史数据刷新图表、统计摘要、西电规则检测和过程能力。
    /// </summary>
    public void Refresh(string machineId)
    {
        if (!_history.TryGetValue(machineId, out var q) || q.Count < Config.MinSampleCount)
        {
            ClearAll();
            return;
        }

        var samples = q.ToArray();
        int n = samples.Length;

        double mean = samples.Average();
        double variance = samples.Sum(x => (x - mean) * (x - mean)) / (n - 1);
        double std = Math.Sqrt(variance);
        double ucl = mean + Config.ControlLimitSigma * std;
        double lcl = mean - Config.ControlLimitSigma * std;
        double warnUcl = mean + Config.WarningLimitSigma * std;
        double warnLcl = mean - Config.WarningLimitSigma * std;

        // ── 更新图表数据点 ──
        _dataPoints.Clear();
        for (int i = 0; i < n; i++)
            _dataPoints.Add(new ObservablePoint(i, samples[i]));

        UpdateLine(_meanLine, 0, n - 1, mean);
        UpdateLine(_uclLine, 0, n - 1, ucl);
        UpdateLine(_lclLine, 0, n - 1, lcl);
        UpdateLine(_warnUclLine, 0, n - 1, warnUcl);
        UpdateLine(_warnLclLine, 0, n - 1, warnLcl);

        // ── 统计越界点 ──
        int ooc = samples.Count(v => v > ucl || v < lcl);

        SigmaText = $"σ={std.ToString(Format)}{Unit}";
        SigmaColor = ooc > 0 ? "#E74C3C" : "#2ECC71";
        StatsText = $"n={n}  x̄={mean.ToString(Format)}  UCL={ucl.ToString(Format)}  LCL={lcl.ToString(Format)}  OOC={ooc}";

        // ── 西电规则检测 ──
        var violations = CheckWesternElectricRules(samples, mean, std);
        if (violations.Count > 0)
        {
            ViolationText = string.Join(" | ", violations.Select(v => $"R{v.RuleNumber}"));
            ViolationColor = "#E74C3C";

            // 触发报警
            if (Config.AlarmEnabled)
            {
                foreach (var v in violations)
                    ViolationRaised?.Invoke(ParamName, $"西电规则 R{v.RuleNumber}: {v.Description}");
            }
        }
        else
        {
            ViolationText = "受控";
            ViolationColor = "#2ECC71";
        }

        // ── 过程能力 Cp/Cpk ──
        UpdateProcessCapability(mean, std);
    }

    // ── 西电规则检测 ────────────────────────────────────────────

    /// <summary>
    /// 对样本数据运行所有已启用的西电规则，返回违规列表。
    /// </summary>
    private List<SpcViolation> CheckWesternElectricRules(double[] samples, double mean, double std)
    {
        var violations = new List<SpcViolation>();
        if (std < 1e-10) return violations; // 标准差为零时无法判定

        int n = samples.Length;

        // Rule 1: 单点超出控制限
        if (Config.Rule1Enabled && n >= 1)
        {
            double ucl = mean + Config.ControlLimitSigma * std;
            double lcl = mean - Config.ControlLimitSigma * std;
            for (int i = n - 1; i >= Math.Max(0, n - 3); i--)
            {
                if (samples[i] > ucl || samples[i] < lcl)
                {
                    violations.Add(new SpcViolation
                    {
                        RuleNumber = 1,
                        Description = $"点 {i} 超出 {Config.ControlLimitSigma}σ 控制限",
                        SampleIndex = i
                    });
                    break;
                }
            }
        }

        // Rule 2: 连续9点在均值同侧
        if (Config.Rule2Enabled && n >= 9)
        {
            int run = 1;
            bool lastAbove = samples[n - 1] >= mean;
            for (int i = n - 2; i >= 0 && run < 9; i--)
            {
                bool above = samples[i] >= mean;
                if (above == lastAbove) run++;
                else break;
            }
            if (run >= 9)
                violations.Add(new SpcViolation { RuleNumber = 2, Description = "连续9点在均值同侧", SampleIndex = n - 1 });
        }

        // Rule 3: 连续6点递增或递减
        if (Config.Rule3Enabled && n >= 6)
        {
            int rising = 1, falling = 1;
            for (int i = n - 1; i >= 1; i--)
            {
                if (samples[i] > samples[i - 1]) { rising++; falling = 1; }
                else if (samples[i] < samples[i - 1]) { falling++; rising = 1; }
                else { rising = 1; falling = 1; }

                if (rising >= 6) { violations.Add(new SpcViolation { RuleNumber = 3, Description = "连续6点递增", SampleIndex = n - 1 }); break; }
                if (falling >= 6) { violations.Add(new SpcViolation { RuleNumber = 3, Description = "连续6点递减", SampleIndex = n - 1 }); break; }
            }
        }

        // Rule 4: 连续14点交替上下
        if (Config.Rule4Enabled && n >= 14)
        {
            int alt = 1;
            for (int i = n - 1; i >= 2; i--)
            {
                bool up = samples[i] > samples[i - 1];
                bool prevUp = samples[i - 1] > samples[i - 2];
                if (up != prevUp) alt++;
                else { alt = 1; }
                if (alt >= 14) { violations.Add(new SpcViolation { RuleNumber = 4, Description = "连续14点交替上下", SampleIndex = n - 1 }); break; }
            }
        }

        // Rule 5: 连续2/3个点超出 2σ（同侧）
        if (Config.Rule5Enabled && n >= 3)
        {
            double warn2Up = mean + 2 * std;
            double warn2Lo = mean - 2 * std;
            int aboveCount = 0, belowCount = 0;
            for (int i = n - 1; i >= Math.Max(0, n - 3); i--)
            {
                if (samples[i] > warn2Up) aboveCount++;
                else if (samples[i] < warn2Lo) belowCount++;
            }
            if (aboveCount >= 2 || belowCount >= 2)
                violations.Add(new SpcViolation { RuleNumber = 5, Description = "3点中2点超出 2σ", SampleIndex = n - 1 });
        }

        // Rule 6: 连续4/5个点超出 1σ（同侧）
        if (Config.Rule6Enabled && n >= 5)
        {
            double warn1Up = mean + std;
            double warn1Lo = mean - std;
            int aboveCount = 0, belowCount = 0;
            for (int i = n - 1; i >= Math.Max(0, n - 5); i--)
            {
                if (samples[i] > warn1Up) aboveCount++;
                else if (samples[i] < warn1Lo) belowCount++;
            }
            if (aboveCount >= 4 || belowCount >= 4)
                violations.Add(new SpcViolation { RuleNumber = 6, Description = "5点中4点超出 1σ", SampleIndex = n - 1 });
        }

        // Rule 7: 连续15点在 1σ 范围内（分层）
        if (Config.Rule7Enabled && n >= 15)
        {
            double upper1 = mean + std;
            double lower1 = mean - std;
            int count = 0;
            for (int i = n - 1; i >= 0; i--)
            {
                if (samples[i] >= lower1 && samples[i] <= upper1) count++;
                else break;
                if (count >= 15) { violations.Add(new SpcViolation { RuleNumber = 7, Description = "连续15点在 1σ 内", SampleIndex = n - 1 }); break; }
            }
        }

        // Rule 8: 连续8点在 1σ 之外
        if (Config.Rule8Enabled && n >= 8)
        {
            double upper1 = mean + std;
            double lower1 = mean - std;
            int count = 0;
            for (int i = n - 1; i >= 0; i--)
            {
                if (samples[i] > upper1 || samples[i] < lower1) count++;
                else break;
                if (count >= 8) { violations.Add(new SpcViolation { RuleNumber = 8, Description = "连续8点在 1σ 外", SampleIndex = n - 1 }); break; }
            }
        }

        return violations;
    }

    // ── 过程能力计算 ────────────────────────────────────────────

    /// <summary>
    /// 计算并显示 Cp 和 Cpk 过程能力指数。
    /// 需要规格限（LSL/USL）已设置且标准差 > 0。
    /// </summary>
    private void UpdateProcessCapability(double mean, double std)
    {
        if (!Config.ShowCpk || double.IsNaN(Config.SpecLsl) || double.IsNaN(Config.SpecUsl) || std < 1e-10)
        {
            CpkText = "";
            return;
        }

        double cp = (Config.SpecUsl - Config.SpecLsl) / (6 * std);
        double cpkUpper = (Config.SpecUsl - mean) / (3 * std);
        double cpkLower = (mean - Config.SpecLsl) / (3 * std);
        double cpk = Math.Min(cpkUpper, cpkLower);

        CpkText = $"Cp={cp:F2}  Cpk={cpk:F2}";
        CpkColor = cpk >= Config.CpkTarget ? "#2ECC71" : "#E74C3C";
    }

    // ── 辅助方法 ────────────────────────────────────────────────

    /// <summary>更新一条水平参考线的两个端点</summary>
    private static void UpdateLine(ObservableCollection<ObservablePoint> line, int x0, int x1, double y)
    {
        line.Clear();
        line.Add(new ObservablePoint(x0, y));
        line.Add(new ObservablePoint(x1, y));
    }

    /// <summary>清空所有图表数据和状态文字</summary>
    private void ClearAll()
    {
        _dataPoints.Clear();
        _meanLine.Clear();
        _uclLine.Clear();
        _lclLine.Clear();
        _warnUclLine.Clear();
        _warnLclLine.Clear();
        SigmaText = "—";
        StatsText = "等待数据...";
        CpkText = "";
        ViolationText = "";
    }

    /// <summary>
    /// 从激活配置更新规格限（LSL/USL），用于 Cpk 计算。
    /// </summary>
    public void UpdateSpecLimits(double lsl, double usl)
    {
        Config.SpecLsl = lsl;
        Config.SpecUsl = usl;
    }
}

/// <summary>
/// SPC（统计过程控制）趋势图标签页的视图模型。
/// 同时显示所有5个工艺参数的趋势图，每个参数一个子图表。
/// 用户只需选择机台，所有参数的图表同步更新。
/// </summary>
public partial class SpcTrendViewModel : ViewModelBase
{
    private readonly MqttEdgeService _mqtt;
    private readonly RecipeService _recipeService;

    [ObservableProperty] private string _selectedMachine = "IMM-001";

    /// <summary>所有参数的子图表集合，绑定到 ItemsControl 显示</summary>
    [ObservableProperty] private ObservableCollection<SpcParamChartViewModel> _paramCharts = new();

    /// <summary>SPC 报警事件，路由到报警日志</summary>
    public event Action<string, string>? SpcAlarmRaised;

    public SpcTrendViewModel(MqttEdgeService mqtt, RecipeService recipeService)
    {
        _mqtt = mqtt;
        _recipeService = recipeService;
        #pragma warning disable CS0618
        _mqtt.CycleCompleted += OnCycleCompleted;
        #pragma warning restore CS0618

        // 创建5个参数的子图表
        ParamCharts = new ObservableCollection<SpcParamChartViewModel>
        {
            new("注射压力", "Bar", "F1", r => r.InjectionPressureBar),
            new("保压压力", "Bar", "F1", r => r.PackingPressureBar),
            new("缓冲量",   "mm",  "F2", r => r.CushionMm),
            new("循环时间", "s",   "F2", r => r.CycleTimeSeconds),
            new("喷嘴温度", "°C",  "F1", r => r.NozzleTempDegC),
        };

        // 注册报警路由
        foreach (var chart in ParamCharts)
            chart.ViolationRaised += (paramName, msg) => SpcAlarmRaised?.Invoke(paramName, msg);

        // 加载激活配置的规格限
        LoadSpecLimitsFromRecipe();
    }

    /// <summary>从激活配置读取规格限，传递给各参数图表用于 Cpk 计算</summary>
    private void LoadSpecLimitsFromRecipe()
    {
        var recipes = _recipeService.Load();
        var active = recipes.FirstOrDefault(r => r.IsActive && r.MachineId == SelectedMachine)
                  ?? recipes.FirstOrDefault(r => r.IsActive && string.IsNullOrEmpty(r.MachineId))
                  ?? recipes.FirstOrDefault();
        if (active?.ParameterLimits == null) return;

        var nameMap = new Dictionary<string, int>
        {
            ["注射压力"] = 0, ["保压压力"] = 1, ["缓冲量"] = 2,
            ["循环时间"] = 3, ["喷嘴温度"] = 4
        };

        foreach (var lim in active.ParameterLimits)
        {
            if (nameMap.TryGetValue(lim.Name, out int idx) && idx < ParamCharts.Count)
                ParamCharts[idx].UpdateSpecLimits(lim.Lsl, lim.Usl);
        }
    }

    /// <summary>外部调用：配置激活后刷新规格限</summary>
    public void ReloadSpecLimits() => LoadSpecLimitsFromRecipe();

    /// <summary>切换机台时重新加载该机台的规格限并刷新图表</summary>
    partial void OnSelectedMachineChanged(string value)
    {
        LoadSpecLimitsFromRecipe();
        RefreshAll();
    }

    /// <summary>
    /// 响应周期完成事件：所有参数同时收集数据，当前机台的图表实时刷新。
    /// </summary>
    private void OnCycleCompleted(string machineId, CycleRecord record)
    {
        foreach (var chart in ParamCharts)
            chart.AddSample(machineId, record);

        if (machineId == SelectedMachine)
            Dispatcher.UIThread.InvokeAsync(RefreshAll);
    }

    /// <summary>刷新所有参数的图表</summary>
    private void RefreshAll()
    {
        foreach (var chart in ParamCharts)
            chart.Refresh(SelectedMachine);
    }
}
