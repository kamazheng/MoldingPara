using MoldingPara.Shared.DTOs;

namespace MoldingPara.Infrastructure.SignalR;

/// <summary>
/// SignalR Hub 客户端强类型接口，定义服务器可以主动推送给浏览器/桌面客户端的所有事件。
/// 服务器在发生以下事件时，通过此接口向所有订阅该机器的前端连接实时推送数据，
/// 无需客户端轮询，实现真正的实时看板。
///
/// 使用方式：
///   服务器端：IHubContext&lt;MachineHub, IMachineHubClient&gt; 注入后调用 Clients.Group(x).方法名(...)
///   客户端端：在 HubConnection 上注册同名方法的处理函数（On("方法名", ...)）
/// </summary>
public interface IMachineHubClient
{
    /// <summary>
    /// 推送：注射周期完成事件。
    /// 每当一个注射周期完成并处理完毕时，向订阅该机器的客户端推送周期详情。
    /// </summary>
    /// <param name="cycle">已完成的注射周期数据，含工艺参数和质量结果</param>
    Task OnCycleCompleted(CycleDto cycle);

    /// <summary>
    /// 推送：机器状态变更事件。
    /// 当机器从运行变为故障、或心跳更新时触发，前端据此更新状态指示灯颜色。
    /// </summary>
    /// <param name="status">机器最新状态，含 OEE、合格率、当前模次等</param>
    Task OnMachineStatusChanged(MachineStatusDto status);

    /// <summary>
    /// 推送：质量决策事件。
    /// 边缘代理完成质量判定后，将决策结果推送给前端质量看板实时显示。
    /// </summary>
    /// <param name="decision">质量决策详情，含结果、违规项和置信度</param>
    Task OnQualityDecision(QualityDecisionDto decision);

    /// <summary>
    /// 推送：SPC 报警事件。
    /// 当统计过程控制检测到过程失控时，立即推送报警通知前端高亮显示。
    /// </summary>
    /// <param name="alarm">SPC 报警详情，含触发规则和参数名称</param>
    Task OnSpcAlarm(SpcAlarmDto alarm);

    /// <summary>
    /// 推送：工厂总览更新事件。
    /// 每次有机器状态或产量变化时触发，用于刷新首页"工厂全景"仪表盘。
    /// </summary>
    /// <param name="overview">最新的工厂汇总数据，含所有机器的状态统计</param>
    Task OnPlantOverviewUpdated(PlantOverviewDto overview);

    /// <summary>
    /// 推送：型腔压力实时波形数据。
    /// 高频推送（约 10 次/秒），供示波器界面实时绘制压力-时间曲线。
    /// 使用 QoS 0（允许丢包），优先保证低延迟。
    /// </summary>
    /// <param name="machineId">产生此压力数据的机器编号</param>
    /// <param name="pressurePoints">压力采样点数组（Bar），按时间顺序排列</param>
    /// <param name="timestamp">此批采样数据对应的时间戳（UTC）</param>
    Task OnCavityPressureLive(string machineId, float[] pressurePoints, DateTimeOffset timestamp);

    /// <summary>
    /// 推送：设备报警触发事件。
    /// 当机器发生硬件报警（超温、超压、机械故障等）时推送，
    /// 前端据此弹出报警提示并更新报警列表。
    /// </summary>
    /// <param name="machineId">发生报警的机器编号</param>
    /// <param name="alarmCode">报警代码，例如 "E001"、"ALM-OVERPRESSURE"</param>
    /// <param name="severity">严重程度："Info"（信息）、"Warning"（警告）、"Critical"（严重）</param>
    /// <param name="description">人类可读的报警描述文字</param>
    Task OnAlarmTriggered(string machineId, string alarmCode, string severity, string description);
}
