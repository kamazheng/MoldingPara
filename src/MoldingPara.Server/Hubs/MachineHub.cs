using Microsoft.AspNetCore.SignalR;
using MoldingPara.Infrastructure.SignalR;

namespace MoldingPara.Server.Hubs;

/// <summary>
/// 注塑机 SignalR Hub，管理浏览器/桌面客户端与服务器之间的实时 WebSocket 连接。
/// 使用强类型 Hub（Hub&lt;IMachineHubClient&gt;），避免字符串方法名拼写错误。
///
/// 连接和分组机制：
///   客户端连接后自动加入 "plant:overview" 分组（接收工厂总览数据）。
///   客户端可主动订阅特定机器，加入 "machine:{id}" 分组（接收该机器实时数据）。
///   可单独订阅实时压力流 "machine:{id}:live"（高频波形数据，不订阅时不推送）。
///
/// Hub 映射路径：/machinehub（在 Program.cs 中配置）
/// </summary>
public class MachineHub : Hub<IMachineHubClient>
{
    private readonly ILogger<MachineHub> _logger;

    /// <summary>构造函数，注入日志记录器</summary>
    public MachineHub(ILogger<MachineHub> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 客户端调用：订阅指定机器的实时数据（周期完成、质量决策、状态变更等）。
    /// 订阅后，该机器的所有实时事件都会推送到此客户端。
    /// 例如：前端打开机器详情页时调用此方法。
    /// </summary>
    /// <param name="machineId">要订阅的机器编号，例如 "IMM-01"</param>
    public async Task SubscribeToMachine(string machineId)
    {
        // 将当前连接加入以机器 ID 命名的 SignalR 分组
        await Groups.AddToGroupAsync(Context.ConnectionId, $"machine:{machineId}");
        _logger.LogDebug("Client {ConnectionId} subscribed to machine {MachineId}", Context.ConnectionId, machineId);
    }

    /// <summary>
    /// 客户端调用：订阅指定机器的型腔压力实时波形数据（高频，约 10 次/秒）。
    /// 与 SubscribeToMachine 分开，因为实时压力数据量较大，按需订阅避免带宽浪费。
    /// 例如：前端打开示波器页面时调用此方法。
    /// </summary>
    /// <param name="machineId">要订阅实时压力的机器编号</param>
    public async Task SubscribeToLivePressure(string machineId)
    {
        // 加入专用的实时压力分组（":live" 后缀区分普通机器数据和高频波形数据）
        await Groups.AddToGroupAsync(Context.ConnectionId, $"machine:{machineId}:live");
    }

    /// <summary>
    /// 客户端调用：取消订阅指定机器（离开机器详情页时调用，减少不必要的推送）。
    /// 同时取消普通数据订阅和实时压力订阅。
    /// </summary>
    /// <param name="machineId">要取消订阅的机器编号</param>
    public async Task UnsubscribeFromMachine(string machineId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"machine:{machineId}");
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"machine:{machineId}:live");
    }

    /// <summary>
    /// 客户端调用：显式订阅工厂总览数据（虽然连接时自动加入，但可供重新订阅使用）。
    /// 订阅后会接收 OnPlantOverviewUpdated 和 OnSpcAlarm（全局）推送。
    /// </summary>
    public async Task SubscribeToPlantOverview()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "plant:overview");
    }

    /// <summary>
    /// 客户端连接事件：新的 WebSocket 连接建立时触发。
    /// 自动将新连接加入 "plant:overview" 分组，确保任何连接的客户端都能接收工厂总览推送。
    /// </summary>
    public override async Task OnConnectedAsync()
    {
        // 所有新连接默认订阅工厂总览，无需客户端额外调用
        await Groups.AddToGroupAsync(Context.ConnectionId, "plant:overview");
        _logger.LogDebug("Client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    /// <summary>
    /// 客户端断开事件：WebSocket 连接断开时触发（浏览器关闭、网络中断等）。
    /// SignalR 会自动从所有分组中移除此连接，无需手动清理。
    /// </summary>
    /// <param name="exception">断开原因（正常断开时为 null，异常断开时包含异常信息）</param>
    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogDebug("Client disconnected: {ConnectionId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}
