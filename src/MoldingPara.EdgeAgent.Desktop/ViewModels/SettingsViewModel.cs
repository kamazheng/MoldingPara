using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoldingPara.EdgeAgent.Desktop.Services;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 连接设置标签页的视图模型，允许操作员配置 MQTT Broker 连接参数和受监控机台列表。
/// 主要功能：
///   1. 修改 MQTT Broker 的 IP 地址和端口，点击"重新连接"按钮生效
///   2. 查看当前连接状态（已连接/未连接/连接中）
///   3. 管理受监控机台ID列表（增加/删除机台）
/// 注意：机台列表目前仅作为参考显示，MQTT使用通配符 + 订阅所有机台，
/// 未来可扩展为只订阅列表中的机台。
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    /// <summary>共享的 MQTT 客户端服务引用，用于触发重连和监听连接状态变化。</summary>
    private readonly MqttEdgeService _mqtt;

    /// <summary>MQTT Broker 主机地址输入框的绑定值，默认为本机 localhost。</summary>
    [ObservableProperty] private string _brokerHost = "localhost";

    /// <summary>MQTT Broker 端口号输入框的绑定值，标准端口为 1883。</summary>
    [ObservableProperty] private int _brokerPort = 1883;

    /// <summary>
    /// 受监控机台ID列表，绑定到界面上的列表控件。
    /// 预置 IMM-001、IMM-002、IMM-003 三台注塑机作为初始值。
    /// </summary>
    [ObservableProperty] private ObservableCollection<string> _machines = new() { "IMM-001", "IMM-002", "IMM-003" };

    /// <summary>新增机台ID输入框的绑定值，点击"添加"按钮后将其加入列表并清空输入框。</summary>
    [ObservableProperty] private string _newMachineId = string.Empty;

    /// <summary>连接状态文字，例如"已连接 localhost:1883"或"未连接"，显示在界面顶部状态区。</summary>
    [ObservableProperty] private string _connectionStatus = "未连接";

    /// <summary>连接状态指示灯颜色，绿色(#2ECC71)=已连接，红色(#E74C3C)=未连接，橙色(#F39C12)=连接中。</summary>
    [ObservableProperty] private string _connectionStatusColor = "#E74C3C";

    /// <summary>
    /// 构造设置页视图模型，注入MQTT服务并初始化连接状态显示。
    /// </summary>
    /// <param name="mqtt">共享的 MQTT 客户端服务实例。</param>
    public SettingsViewModel(MqttEdgeService mqtt)
    {
        _mqtt = mqtt;
        // 订阅连接状态变化事件，实时更新界面显示
        _mqtt.ConnectionChanged += OnConnectionChanged;
        // 初始化时同步显示当前连接状态（避免界面刚打开时状态不准确）
        UpdateConnectionStatus(_mqtt.IsConnected);
    }

    /// <summary>
    /// 响应 MQTT 连接状态变化事件，切换到UI线程后更新状态显示。
    /// </summary>
    /// <param name="connected">true=已连接，false=已断开。</param>
    private void OnConnectionChanged(bool connected)
    {
        Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => UpdateConnectionStatus(connected));
    }

    /// <summary>
    /// 根据连接状态更新状态文字和颜色（已连接显示Broker地址和端口，断开只显示"未连接"）。
    /// </summary>
    /// <param name="connected">true=已连接，false=未连接。</param>
    private void UpdateConnectionStatus(bool connected)
    {
        if (connected)
        {
            // 连接成功时显示当前连接的 Broker 地址，便于确认连接目标正确
            ConnectionStatus = $"已连接  {BrokerHost}:{BrokerPort}";
            ConnectionStatusColor = "#2ECC71"; // 绿色
        }
        else
        {
            ConnectionStatus = "未连接";
            ConnectionStatusColor = "#E74C3C"; // 红色
        }
    }

    /// <summary>
    /// 重新连接命令：先更新 Broker 配置参数，断开旧连接，再发起新连接。
    /// 连接过程中将状态设为橙色"连接中..."，给用户视觉反馈。
    /// 该方法为异步命令，执行期间UI不会阻塞。
    /// </summary>
    [RelayCommand]
    private async Task ReconnectAsync()
    {
        // 立即给用户视觉反馈：橙色表示正在连接
        ConnectionStatus = "连接中...";
        ConnectionStatusColor = "#F39C12";
        // 将界面上的最新地址和端口写入 MQTT 服务
        _mqtt.Configure(BrokerHost, BrokerPort);
        // 先断开旧连接，再建立新连接
        await _mqtt.DisconnectAsync();
        await _mqtt.ConnectAsync();
        // 连接结果通过 ConnectionChanged 事件回调，由 OnConnectionChanged 更新最终状态
    }

    /// <summary>
    /// 添加机台命令：将 NewMachineId 输入框中的文本添加到机台列表（去除首尾空格，且不重复添加）。
    /// 添加成功后自动清空输入框，方便连续添加多台机器。
    /// </summary>
    [RelayCommand]
    private void AddMachine()
    {
        if (!string.IsNullOrWhiteSpace(NewMachineId) && !Machines.Contains(NewMachineId))
        {
            Machines.Add(NewMachineId.Trim()); // Trim() 去除意外输入的空格
            NewMachineId = string.Empty;       // 清空输入框
        }
    }

    /// <summary>
    /// 删除机台命令：从机台列表中移除指定ID的机台。
    /// 通过命令参数传入要删除的机台ID，绑定在列表项的删除按钮上。
    /// </summary>
    /// <param name="machineId">要删除的机台ID字符串。</param>
    [RelayCommand]
    private void RemoveMachine(string machineId)
    {
        Machines.Remove(machineId);
    }
}
