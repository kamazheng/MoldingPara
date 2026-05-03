using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.EdgeAgent.Desktop.Services;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 质量看板中单行参数显示的数据行模型，用于在参数表格中展示工艺参数的最新值。
/// 每一行对应一个工艺参数（如注射压力），包含参数名、当前值和单位。
/// 使用 [ObservableProperty] 特性自动生成属性变更通知，确保界面实时刷新。
/// </summary>
public partial class QualityParamRow : ObservableObject
{
    /// <summary>参数名称（中文），例如"注射压力"、"缓冲量"。</summary>
    [ObservableProperty] private string _paramName = string.Empty;

    /// <summary>该参数的最新测量值（字符串格式），例如"1023.4"。</summary>
    [ObservableProperty] private string _value = string.Empty;

    /// <summary>参数单位，例如"Bar"、"mm"、"s"、"°C"。</summary>
    [ObservableProperty] private string _unit = string.Empty;

    /// <summary>规格下限（LSL），例如"800.0"。</summary>
    [ObservableProperty] private string _lsl = string.Empty;

    /// <summary>名义值（Nominal/目标值），例如"1000.0"。</summary>
    [ObservableProperty] private string _nominal = string.Empty;

    /// <summary>规格上限（USL），例如"1200.0"。</summary>
    [ObservableProperty] private string _usl = string.Empty;

    /// <summary>参数状态颜色：绿色=正常，橙色=警告区，红色=超限。</summary>
    [ObservableProperty] private string _statusColor = "#95A5A6";
}

/// <summary>
/// 质量看板标签页的视图模型，负责展示最新一个注射周期的质量判定结果和关键工艺参数。
/// 主要功能：
///   1. 大型彩色横幅（Banner）显示合格/疑似/废品判定结果，让操作员一眼看清质量状态
///   2. 参数表格显示注射压力、保压压力、缓冲量、循环时间、喷嘴温度的最新值
///   3. 最近20个周期的历史列表，供操作员快速回顾趋势
/// 数据来源：订阅 MqttEdgeService.CycleCompleted 事件，每个周期完成时自动更新。
/// </summary>
public partial class QualityViewModel : ViewModelBase
{
    /// <summary>MQTT客户端服务引用，用于订阅周期完成事件。</summary>
    private readonly MqttEdgeService _mqtt;

    /// <summary>配置服务引用，用于读取激活配置的规格限进行质量判定。</summary>
    private readonly RecipeService _recipeService;

    /// <summary>最近历史记录保留的最大条数，超出后自动删除最旧的记录。</summary>
    private const int MaxRecentCycles = 20;

    /// <summary>最新周期的质量结果文字（"Good"/"Suspect"/"Scrap"），供XAML绑定显示。</summary>
    [ObservableProperty] private string _latestQuality = "—";

    /// <summary>质量结果横幅的背景颜色，绿/橙/红分别对应合格/疑似/废品。</summary>
    [ObservableProperty] private string _qualityBannerColor = "#2C3E50";

    /// <summary>质量结果横幅显示的文字，包含中英文结果和周期号，例如"合格  GOOD — #42"。</summary>
    [ObservableProperty] private string _qualityBannerText = "等待数据...";

    /// <summary>工艺参数表格的数据集合，每行对应一个参数，初始化后只更新Value字段。</summary>
    [ObservableProperty] private ObservableCollection<QualityParamRow> _parameters = new();

    /// <summary>最近 MaxRecentCycles 个周期的记录列表，新记录插入头部，旧记录从尾部移除。</summary>
    [ObservableProperty] private ObservableCollection<CycleRecord> _recentCycles = new();

    /// <summary>当前显示的机台编号，由 MainWindowViewModel 全局机台切换时推送。</summary>
    public string SelectedMachine { get; set; } = "IMM-001";

    /// <summary>
    /// 构造质量看板视图模型，注入MQTT服务并初始化参数表格的行结构。
    /// </summary>
    public QualityViewModel(MqttEdgeService mqtt, RecipeService recipeService)
    {
        _mqtt = mqtt;
        _recipeService = recipeService;
        _mqtt.CycleCompleted += OnCycleCompleted;
        LoadActiveRecipeLimits();
    }

    /// <summary>
    /// 初始化参数表格的固定行结构（参数名和单位），值初始显示为"—"等待真实数据到来。
    /// 这5个参数与 MoldRecipe 默认参数限对应，便于将来扩展为和配方联动的规格限对比显示。
    /// </summary>
    /// <summary>当前生效的规格限（从激活配置动态加载）。</summary>
    private (double Lsl, double Nom, double Usl)[] _activeSpecs = Array.Empty<(double, double, double)>();

    /// <summary>
    /// 从激活的模具配置加载规格限，初始化参数卡片。
    /// 如果没有激活配置，使用第一个配置；如果没有任何配置，使用内置默认值。
    /// </summary>
    private void LoadActiveRecipeLimits()
    {
        var recipes = _recipeService.Load();
        // 优先读当前机台的激活配方，fallback 通用激活配方，再 fallback 第一个
        var active = recipes.FirstOrDefault(r => r.IsActive && r.MachineId == SelectedMachine)
                  ?? recipes.FirstOrDefault(r => r.IsActive && string.IsNullOrEmpty(r.MachineId))
                  ?? recipes.FirstOrDefault();

        if (active?.ParameterLimits is { Count: > 0 } limits)
        {
            // 按参数名映射到固定5参数顺序
            var nameMap = new Dictionary<string, int>
            {
                ["注射压力"] = 0, ["保压压力"] = 1, ["缓冲量"] = 2,
                ["循环时间"] = 3, ["喷嘴温度"] = 4
            };

            _activeSpecs = new (double, double, double)[5];
            var rows = new QualityParamRow[5];
            string[] units = { "Bar", "Bar", "mm", "s", "°C" };
            string[] names = { "注射压力", "保压压力", "缓冲量", "循环时间", "喷嘴温度" };

            // 先用内置默认值填充
            for (int i = 0; i < 5; i++)
            {
                _activeSpecs[i] = (0, 0, double.MaxValue);
                rows[i] = new QualityParamRow
                {
                    ParamName = names[i], Value = "—", Unit = units[i],
                    Lsl = "—", Nominal = "—", Usl = "—"
                };
            }

            // 用配置中的限值覆盖
            foreach (var lim in limits)
            {
                if (nameMap.TryGetValue(lim.Name, out int idx))
                {
                    _activeSpecs[idx] = (lim.Lsl, lim.Nominal, lim.Usl);
                    rows[idx].Lsl = lim.Lsl.ToString("G");
                    rows[idx].Nominal = lim.Nominal.ToString("G");
                    rows[idx].Usl = lim.Usl.ToString("G");
                }
            }

            Parameters = new ObservableCollection<QualityParamRow>(rows);
        }
        else
        {
            // 无配置时使用内置默认值
            _activeSpecs = new[]
            {
                (650.0, 900.0, 1200.0), (400.0, 640.0, 900.0), (3.0, 5.5, 8.0),
                (15.0, 30.0, 50.0), (230.0, 260.0, 300.0)
            };
            Parameters = new ObservableCollection<QualityParamRow>
            {
                new() { ParamName = "注射压力", Value = "—", Unit = "Bar", Lsl = "650",  Nominal = "900",  Usl = "1200" },
                new() { ParamName = "保压压力", Value = "—", Unit = "Bar", Lsl = "400",  Nominal = "640",  Usl = "900"  },
                new() { ParamName = "缓冲量",   Value = "—", Unit = "mm",  Lsl = "3.0",  Nominal = "5.5",  Usl = "8.0"  },
                new() { ParamName = "循环时间", Value = "—", Unit = "s",   Lsl = "15",   Nominal = "30",   Usl = "50"   },
                new() { ParamName = "喷嘴温度", Value = "—", Unit = "°C",  Lsl = "230",  Nominal = "260",  Usl = "300"  },
            };
        }
    }

    /// <summary>
    /// 外部调用：当配置被激活时刷新规格限。
    /// </summary>
    public void ReloadLimits() => LoadActiveRecipeLimits();

    /// <summary>
    /// 响应周期完成事件，更新质量横幅、参数表格和历史列表。
    /// 切换到UI线程执行，确保所有界面绑定属性的更新在正确线程上进行。
    /// </summary>
    /// <param name="machineId">发出事件的机台ID（当前版本合并显示，不做机台过滤）。</param>
    /// <param name="record">包含完整工艺数据和质量判定结果的周期记录。</param>
    /// <summary>
    /// 根据实际值与规格限的关系返回状态颜色。
    /// 在规格限内 → 绿色；接近边界（10%警告区）→ 橙色；超出规格限 → 红色。
    /// </summary>
    private static string GetStatusColor(double value, (double Lsl, double Nom, double Usl) spec)
    {
        if (value < spec.Lsl || value > spec.Usl)
            return "#E74C3C"; // 红色：超限

        double range = spec.Usl - spec.Lsl;
        double warnMargin = range * 0.1; // 10% 警告区
        if (value < spec.Lsl + warnMargin || value > spec.Usl - warnMargin)
            return "#F39C12"; // 橙色：接近边界

        return "#2ECC71"; // 绿色：正常
    }

    private void OnCycleCompleted(string machineId, CycleRecord record)
    {
        // 只显示当前选中机台的数据
        if (machineId != SelectedMachine) return;

        Dispatcher.UIThread.InvokeAsync(() =>
        {

            // 更新最新质量结果文字
            LatestQuality = record.QualityResult;

            // 根据质量结果设置横幅颜色和文字（中英双语显示，便于国际化团队阅读）
            (QualityBannerColor, QualityBannerText) = record.QualityResult switch
            {
                "Good"    => ("#27AE60", $"合格  GOOD — #{record.CycleNumber}"),    // 绿色
                "Suspect" => ("#E67E22", $"疑似  SUSPECT — #{record.CycleNumber}"), // 橙色
                "Scrap"   => ("#C0392B", $"废品  SCRAP — #{record.CycleNumber}"),   // 红色
                _         => ("#7F8C8D", $"待判定 — #{record.CycleNumber}")         // 灰色
            };

            // 更新参数表格中各行的最新值和状态颜色
            if (Parameters.Count >= 5)
            {
                double[] values = {
                    record.InjectionPressureBar,
                    record.PackingPressureBar,
                    record.CushionMm,
                    record.CycleTimeSeconds,
                    record.NozzleTempDegC
                };
                string[] formats = { "F1", "F1", "F2", "F2", "F1" };

                for (int i = 0; i < 5; i++)
                {
                    Parameters[i].Value = values[i].ToString(formats[i]);
                    Parameters[i].StatusColor = GetStatusColor(values[i], _activeSpecs[i]);
                }
            }

            // 检查是否已存在同一条记录（quality/decision 合并后会再次触发 CycleCompleted）
            // 如果已存在，只需刷新列表显示（记录对象已被 MqttEdgeService 原地更新了 QualityResult）
            bool alreadyInList = RecentCycles.Contains(record);
            if (alreadyInList)
            {
                // 强制刷新列表显示：移除再插回原位，触发 ObservableCollection 变更通知
                int idx = RecentCycles.IndexOf(record);
                RecentCycles.RemoveAt(idx);
                RecentCycles.Insert(idx, record);
            }
            else
            {
                // 新记录插入列表头部（最新在上），超出上限时删除最旧的记录
                RecentCycles.Insert(0, record);
                while (RecentCycles.Count > MaxRecentCycles)
                    RecentCycles.RemoveAt(RecentCycles.Count - 1);
            }
        });
    }
}
