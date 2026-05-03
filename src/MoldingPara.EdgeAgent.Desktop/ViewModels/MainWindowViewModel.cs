using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.EdgeAgent.Desktop.Services;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 主窗口视图模型，是整个HMI应用的顶层协调者。
/// 负责：
///   1. 创建并持有所有子ViewModel（示波器、质量看板、过程窗口、配方、设置、SPC趋势、报警日志）
///   2. 持有全局唯一的 MqttEdgeService 实例，并将其注入各子ViewModel
///   3. 维护顶部状态栏的连接状态显示
///   4. 统计当前班次的生产计数（总数/合格/废品/良品率）
///   5. 将过程窗口的报警事件路由到报警日志ViewModel
/// 应用启动时由 App.axaml.cs 实例化，并赋值给 MainWindow 的 DataContext。
/// </summary>
public partial class MainWindowViewModel : ViewModelBase
{
    /// <summary>全局唯一的 MQTT 客户端服务，所有子ViewModel共享同一个连接实例。</summary>
    public MqttEdgeService MqttService { get; }

    /// <summary>示波器标签页的视图模型，显示实时压力曲线。</summary>
    public OscilloscopeViewModel Oscilloscope { get; }

    /// <summary>质量看板标签页的视图模型，显示最新周期的质量判定结果和工艺参数。</summary>
    public QualityViewModel Quality { get; }

    /// <summary>过程窗口标签页的视图模型，显示各参数相对于规格限的实时偏差。</summary>
    public ProcessWindowViewModel ProcessWindow { get; }

    /// <summary>配方管理标签页的视图模型，提供配方的增删改查和激活功能。</summary>
    public RecipeViewModel Recipe { get; }

    /// <summary>连接设置标签页的视图模型，允许用户修改 MQTT Broker 地址和端口。</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>SPC趋势图标签页的视图模型，显示选定参数的滚动趋势和3σ控制限。</summary>
    public SpcTrendViewModel SpcTrend { get; }

    /// <summary>报警日志标签页的视图模型，记录质量报警、过程报警和连接报警，并显示分拣门状态。</summary>
    public AlarmLogViewModel AlarmLog { get; }

    /// <summary>全局机台列表，所有标签页共用同一份。</summary>
    public List<string> Machines { get; } = new() { "IMM-001", "IMM-002", "IMM-003" };

    /// <summary>
    /// 当前全局选中的机台。切换时同步到所有子ViewModel（示波器、过程窗口、SPC、配方）。
    /// </summary>
    [ObservableProperty] private string _selectedMachine = "IMM-001";

    /// <summary>机台切换时将选中的机台同步到所有关心机台的子ViewModel。</summary>
    partial void OnSelectedMachineChanged(string value)
    {
        Oscilloscope.SelectedMachine = value;
        ProcessWindow.SelectedMachine = value;
        SpcTrend.SelectedMachine = value;
        Recipe.SelectedMachine = value;
        Quality.SelectedMachine = value;
    }

    /// <summary>顶部状态栏连接状态文字，例如"已连接 MQTT"或"未连接"。</summary>
    [ObservableProperty] private string _connectionStatus = "未连接";

    /// <summary>连接状态指示灯颜色，绿色(#2ECC71)=已连接，红色(#E74C3C)=未连接。</summary>
    [ObservableProperty] private string _connectionStatusColor = "#E74C3C";

    /// <summary>当前选中的标签页索引（从0开始），用于Tab控件的双向绑定。</summary>
    [ObservableProperty] private int _selectedTabIndex;

    /// <summary>当前班次开始时间，用于未来扩展"班次统计复位"功能。</summary>
    private readonly DateTimeOffset _shiftStart = DateTimeOffset.Now;

    // ── 帮助面板 ────────────────────────────────────────────────────
    /// <summary>帮助面板是否展开。</summary>
    [ObservableProperty] private bool _isHelpOpen;

    /// <summary>帮助面板宽度（展开时320px，收起时0）。</summary>
    [ObservableProperty] private double _helpPanelWidth;

    /// <summary>当前标签页对应的帮助内容。</summary>
    [ObservableProperty] private HelpPage _currentHelp = HelpContentProvider.GetPage(0);

    /// <summary>"使用帮助"章节是否展开。</summary>
    [ObservableProperty] private bool _isUsageHelpExpanded = true;

    /// <summary>"专业知识"章节是否展开。</summary>
    [ObservableProperty] private bool _isProKnowledgeExpanded;

    // ── 班次统计 ────────────────────────────────────────────────────
    /// <summary>当前班次合格品数量，每收到质量结果为"Good"的周期记录时自增。</summary>
    [ObservableProperty] private int _shiftGood;

    /// <summary>当前班次废品数量，每收到质量结果为"Scrap"的周期记录时自增。</summary>
    [ObservableProperty] private int _shiftScrap;

    /// <summary>当前班次总周期数（合格+疑似+废品之和），每收到任意周期记录时自增。</summary>
    [ObservableProperty] private int _shiftTotal;

    /// <summary>当前班次良品率字符串，格式为"99.1%"；无数据时显示"—"。</summary>
    [ObservableProperty] private string _shiftGoodRate = "—";

    /// <summary>
    /// 构造主窗口视图模型：创建所有子ViewModel、注册事件、启动MQTT连接。
    /// 整个初始化链在此完成，保证所有ViewModel在UI显示前已就绪。
    /// </summary>
    public MainWindowViewModel()
    {
        // 创建全局MQTT服务、配方服务和嵌入式质量引擎
        MqttService = new MqttEdgeService();
        var recipeService = new RecipeService();
        var qualityEngine = new QualityEngine(recipeService);

        // 将嵌入式质量引擎注入 MQTT 服务（合并自独立 EdgeAgent 进程）
        MqttService.SetQualityEngine(qualityEngine);

        // 将 MqttService 注入各子ViewModel，使它们能够独立订阅所需事件
        Oscilloscope   = new OscilloscopeViewModel(MqttService);
        Quality        = new QualityViewModel(MqttService, recipeService);
        ProcessWindow  = new ProcessWindowViewModel(MqttService);
        Recipe         = new RecipeViewModel(recipeService);
        Settings       = new SettingsViewModel(MqttService);
        SpcTrend       = new SpcTrendViewModel(MqttService, recipeService);
        AlarmLog       = new AlarmLogViewModel(MqttService);

        // 将过程窗口的过程报警事件路由到报警日志（跨ViewModel通信）
        ProcessWindow.ProcessAlarmRaised += (machineId, msg) => AlarmLog.RaiseProcessAlarm(machineId, msg);

        // 配置激活时，通知质量看板、SPC趋势和质量引擎重新加载规格限
        Recipe.RecipeActivated += () => Quality.ReloadLimits();
        Recipe.RecipeActivated += () => SpcTrend.ReloadSpecLimits();
        Recipe.RecipeActivated += () => qualityEngine.ReloadSpecLimits();

        // SPC 违规报警路由到报警日志
        SpcTrend.SpcAlarmRaised += (paramName, msg) => AlarmLog.RaiseSpcAlarm(paramName, msg);

        // 订阅连接状态变化，驱动顶部状态栏更新
        MqttService.ConnectionChanged += OnConnectionChanged;
        // 订阅周期完成事件，累加班次生产计数
        MqttService.CycleCompleted    += OnCycleCompletedForShift;

        // 在后台线程启动MQTT连接，避免阻塞UI线程
        _ = Task.Run(async () => await MqttService.ConnectAsync());
    }

    /// <summary>切换帮助面板展开/收起。</summary>
    [RelayCommand]
    private void ToggleHelp()
    {
        IsHelpOpen = !IsHelpOpen;
        HelpPanelWidth = IsHelpOpen ? 320 : 0;
    }

    /// <summary>当标签页切换时，自动更新帮助内容为对应页面的帮助文档。</summary>
    partial void OnSelectedTabIndexChanged(int value)
    {
        CurrentHelp = HelpContentProvider.GetPage(value);
    }

    /// <summary>
    /// 每次收到周期完成事件时更新班次生产统计数据。
    /// 切换到UI线程执行，确保 ObservableProperty 变更能触发界面刷新。
    /// </summary>
    /// <param name="machineId">发出周期完成事件的机台ID（本方法中仅用于计数，不区分机台）。</param>
    /// <param name="record">包含质量结果的周期记录，用于分类计入合格/废品计数。</param>
    private void OnCycleCompletedForShift(string machineId, CycleRecord record)
    {
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            ShiftTotal++; // 无论质量结果如何，总数都加1
            if (record.QualityResult == "Good") ShiftGood++;
            else if (record.QualityResult == "Scrap") ShiftScrap++;

            // 重新计算良品率，保留1位小数；无数据时显示破折号
            ShiftGoodRate = ShiftTotal > 0
                ? $"{ShiftGood * 100.0 / ShiftTotal:F1}%"
                : "—";
        });
    }

    /// <summary>
    /// 响应 MQTT 连接状态变化，更新顶部状态栏的文字和颜色。
    /// 切换到UI线程执行，确保界面属性在正确线程上更新。
    /// </summary>
    /// <param name="connected">true=刚刚连接成功，false=刚刚断开连接。</param>
    private void OnConnectionChanged(bool connected)
    {
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (connected)
            {
                ConnectionStatus = "已连接 MQTT";
                ConnectionStatusColor = "#2ECC71"; // 绿色表示已连接
            }
            else
            {
                ConnectionStatus = "未连接";
                ConnectionStatusColor = "#E74C3C"; // 红色表示未连接
            }
        });
    }
}
