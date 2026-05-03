using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoldingPara.EdgeAgent.Desktop.Models;
using MoldingPara.EdgeAgent.Desktop.Services;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 单条报警记录，包含时间戳、来源机台、报警类别、报警描述和确认状态。
/// 类别（Category）决定在界面上显示的颜色严重等级。
/// 类别取值：
///   "质量" — 产品质量异常（废品或疑似品），颜色为红色或橙色
///   "过程" — 工艺参数超出过程窗口设定范围，颜色为橙色
///   "连接" — MQTT 连接断开，颜色为红色
/// </summary>
public partial class AlarmEntry : ObservableObject
{
    /// <summary>报警发生的本地时间，格式为"HH:mm:ss"，例如"14:35:02"。</summary>
    [ObservableProperty] private string _timestamp = string.Empty;

    /// <summary>触发报警的机台编号，例如"IMM-001"；系统报警时为"系统"。</summary>
    [ObservableProperty] private string _machineId = string.Empty;

    /// <summary>报警类别："质量" / "过程" / "连接"，决定图标颜色和过滤条件。</summary>
    [ObservableProperty] private string _category = string.Empty;

    /// <summary>报警详细描述文字，包含周期号、参数值等具体信息，方便操作员快速判断原因。</summary>
    [ObservableProperty] private string _message = string.Empty;

    /// <summary>是否已被操作员确认。未确认的报警会计入 UnacknowledgedCount 计数器并高亮显示。</summary>
    [ObservableProperty] private bool _acknowledged;

    /// <summary>
    /// 根据报警类别和内容返回对应的显示颜色（十六进制颜色字符串）。
    ///   质量废品   → 深红 #C0392B
    ///   质量疑似   → 橙色 #E67E22
    ///   过程报警   → 橙色 #E67E22
    ///   连接断开   → 亮红 #E74C3C
    ///   其他/默认  → 灰色 #7F8C8D
    /// </summary>
    public string SeverityColor => Category switch
    {
        "质量" when Message.Contains("废品")   => "#C0392B", // 废品：深红
        "质量" when Message.Contains("疑似")   => "#E67E22", // 疑似：橙色
        "过程"                                  => "#E67E22", // 过程：橙色
        "SPC"                                   => "#9B59B6", // SPC违规：紫色
        "连接"                                  => "#E74C3C", // 连接：亮红
        _                                       => "#7F8C8D"  // 未知：灰色
    };
}

/// <summary>
/// 报警日志标签页的视图模型，同时负责分拣门状态显示。
/// 主要功能：
///   1. 自动收集质量报警（废品/疑似品周期）和连接报警（MQTT断开）
///   2. 接收来自 ProcessWindowViewModel 的过程报警（工艺参数越限）
///   3. 支持单条确认、全部确认、清除已确认三种操作
///   4. 显示最新周期的分拣门动作（进入哪个料仓）和三个料仓的累计计数
/// 最多保留 100 条报警记录，超出后自动删除最旧的记录。
/// </summary>
public partial class AlarmLogViewModel : ViewModelBase
{
    /// <summary>共享的 MQTT 客户端服务引用，用于订阅周期完成和连接状态变化事件。</summary>
    private readonly MqttEdgeService _mqtt;

    /// <summary>报警列表最大保留条数，超出后删除最旧的记录防止内存无限增长。</summary>
    private const int MaxAlarms = 100;

    /// <summary>报警记录的可观察集合，新报警插入头部（最新在上），绑定到界面列表控件。</summary>
    [ObservableProperty] private ObservableCollection<AlarmEntry> _alarms = new();

    /// <summary>当前未确认的报警数量，显示在标签页标题上作为提醒徽标。</summary>
    [ObservableProperty] private int _unacknowledgedCount;

    // ─── 分拣门状态区域 ───────────────────────────────────────────────

    /// <summary>最新周期的分拣结果标签，例如"仓 1  合格"，等待数据时显示"等待分拣..."。</summary>
    [ObservableProperty] private string _lastBinLabel = "等待分拣...";

    /// <summary>分拣结果标签的背景颜色，绿/橙/红对应合格/疑似/废品。</summary>
    [ObservableProperty] private string _lastBinColor  = "#2C3E50";

    /// <summary>触发最近一次分拣动作的机台编号，用于在多机环境中追溯来源。</summary>
    [ObservableProperty] private string _lastBinMachine = "—";

    /// <summary>1号料仓（合格品仓）的累计入仓件数。</summary>
    [ObservableProperty] private int _bin1Count;

    /// <summary>2号料仓（疑似品仓）的累计入仓件数。</summary>
    [ObservableProperty] private int _bin2Count;

    /// <summary>3号料仓（废品仓）的累计入仓件数。</summary>
    [ObservableProperty] private int _bin3Count;

    /// <summary>
    /// 构造报警日志视图模型，订阅 MQTT 服务的相关事件。
    /// </summary>
    /// <param name="mqtt">共享的 MQTT 客户端服务实例。</param>
    public AlarmLogViewModel(MqttEdgeService mqtt)
    {
        _mqtt = mqtt;
        _mqtt.CycleCompleted    += OnCycleCompleted;    // 周期完成：更新分拣状态，检查是否需要报警
        _mqtt.ConnectionChanged += OnConnectionChanged; // 连接变化：断开时产生连接报警
    }

    /// <summary>
    /// 响应周期完成事件：更新分拣门状态和料仓计数，并对非合格品自动产生质量报警。
    /// 切换到UI线程执行，确保界面绑定属性在正确线程上更新。
    /// </summary>
    /// <param name="machineId">触发事件的机台ID。</param>
    /// <param name="record">周期记录，包含质量结果和分拣仓编号。</param>
    private void OnCycleCompleted(string machineId, CycleRecord record)
    {
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            // 更新分拣来源机台
            LastBinMachine = machineId;

            // 按分拣仓编号累加计数
            switch (record.SortingBin)
            {
                case 1: Bin1Count++; break; // 合格品仓
                case 2: Bin2Count++; break; // 疑似品仓
                case 3: Bin3Count++; break; // 废品仓
            }

            // 更新分拣状态标签文字和颜色
            (LastBinLabel, LastBinColor) = record.QualityResult switch
            {
                "Good"    => ($"仓 {record.SortingBin}  合格", "#27AE60"), // 绿色
                "Suspect" => ($"仓 {record.SortingBin}  疑似", "#E67E22"), // 橙色
                "Scrap"   => ($"仓 {record.SortingBin}  废品", "#C0392B"), // 红色
                _         => ($"仓 {record.SortingBin}", "#7F8C8D")        // 灰色
            };

            // 非合格品自动产生质量报警，废品和疑似品的报警信息内容不同
            if (record.QualityResult != "Good")
            {
                string msg = record.QualityResult == "Scrap"
                    ? $"废品  周期#{record.CycleNumber}  注射压力={record.InjectionPressureBar:F1}Bar"
                    : $"疑似不合格  周期#{record.CycleNumber}  缓冲量={record.CushionMm:F2}mm";

                AddAlarm(machineId, "质量", msg);
            }
        });
    }

    /// <summary>
    /// 响应 MQTT 连接状态变化事件：连接断开时产生"连接"类别的报警记录。
    /// 连接恢复不产生报警（用主窗口状态栏颜色反映即可）。
    /// </summary>
    /// <param name="connected">true=已连接（忽略），false=断开（产生报警）。</param>
    private void OnConnectionChanged(bool connected)
    {
        if (!connected)
            Dispatcher.UIThread.InvokeAsync(() => AddAlarm("系统", "连接", "MQTT 连接断开"));
    }

    /// <summary>
    /// 由 ProcessWindowViewModel 通过 MainWindowViewModel 的事件路由调用，
    /// 将过程窗口检测到的工艺参数越限报警添加到本报警日志。
    /// </summary>
    /// <param name="machineId">触发过程报警的机台ID。</param>
    /// <param name="message">报警描述文字，例如"注射压力 1350Bar 超出 USL 1200Bar"。</param>
    public void RaiseProcessAlarm(string machineId, string message)
    {
        Dispatcher.UIThread.InvokeAsync(() => AddAlarm(machineId, "过程", message));
    }

    /// <summary>
    /// 由 SpcTrendViewModel 通过 MainWindowViewModel 的事件路由调用，
    /// 将SPC西电规则违规报警添加到本报警日志。
    /// </summary>
    /// <param name="paramName">触发SPC违规的参数名称，例如"注射压力"。</param>
    /// <param name="message">违规描述文字，例如"西电规则 R1: 点 29 超出 3σ 控制限"。</param>
    public void RaiseSpcAlarm(string paramName, string message)
    {
        Dispatcher.UIThread.InvokeAsync(() => AddAlarm("SPC", "SPC", $"[{paramName}] {message}"));
    }

    /// <summary>
    /// 内部方法：创建一条报警记录并插入列表头部，同时维护最大条数限制和未确认计数。
    /// </summary>
    /// <param name="machineId">报警来源机台ID。</param>
    /// <param name="category">报警类别："质量"、"过程"或"连接"。</param>
    /// <param name="message">报警详细描述文字。</param>
    private void AddAlarm(string machineId, string category, string message)
    {
        var entry = new AlarmEntry
        {
            Timestamp    = DateTime.Now.ToString("HH:mm:ss"), // 取本地时间，格式 HH:mm:ss
            MachineId    = machineId,
            Category     = category,
            Message      = message,
            Acknowledged = false // 新报警默认未确认
        };

        // 新报警插入列表头部（最新在上）
        Alarms.Insert(0, entry);
        // 超出上限时删除最旧的一条（列表尾部）
        while (Alarms.Count > MaxAlarms)
            Alarms.RemoveAt(Alarms.Count - 1);

        // 重新计算未确认数量
        UnacknowledgedCount = Alarms.Count(a => !a.Acknowledged);
    }

    /// <summary>
    /// 单条确认命令：将指定报警标记为已确认，并更新未确认计数。
    /// 绑定在列表每行的"确认"按钮上，参数为该行的 AlarmEntry 对象。
    /// </summary>
    /// <param name="entry">要确认的报警条目。</param>
    [RelayCommand]
    private void Acknowledge(AlarmEntry entry)
    {
        entry.Acknowledged = true;
        UnacknowledgedCount = Alarms.Count(a => !a.Acknowledged);
    }

    /// <summary>
    /// 全部确认命令：一次性将所有报警标记为已确认，将未确认计数清零。
    /// 适用于班次交接时快速清除所有待处理报警的场景。
    /// </summary>
    [RelayCommand]
    private void AcknowledgeAll()
    {
        foreach (var a in Alarms) a.Acknowledged = true;
        UnacknowledgedCount = 0;
    }

    /// <summary>
    /// 清除已确认命令：从列表中删除所有已确认的报警记录，保留未确认的。
    /// 用于定期清理历史报警，保持列表整洁。
    /// </summary>
    [RelayCommand]
    private void ClearAcknowledged()
    {
        var toRemove = Alarms.Where(a => a.Acknowledged).ToList();
        foreach (var a in toRemove) Alarms.Remove(a);
        // 删除后重新统计（理论上应为0，但显式重算更安全）
        UnacknowledgedCount = Alarms.Count(a => !a.Acknowledged);
    }
}
