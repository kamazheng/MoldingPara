namespace MoldingPara.Shared.DTOs;

/// <summary>
/// 整个工厂（车间）的生产概况数据传输对象。
/// 汇总所有注塑机的状态，供中心看板首页的"工厂总览"模块使用。
/// 由服务器端的 MachineRegistry 实时聚合计算，通过 REST API 或 SignalR 推送给前端。
/// </summary>
public class PlantOverviewDto
{
    /// <summary>工厂已接入（注册）的注塑机总台数</summary>
    public int TotalMachines { get; set; }

    /// <summary>当前状态为"运行中"的机器台数</summary>
    public int RunningMachines { get; set; }

    /// <summary>当前状态为"故障"的机器台数</summary>
    public int FaultMachines { get; set; }

    /// <summary>当前状态为"空闲"（未生产但正常）的机器台数</summary>
    public int IdleMachines { get; set; }

    /// <summary>
    /// 全厂平均 OEE（百分比，0～100）。
    /// 等于所有运行中机器 OEE 的算术平均值。
    /// </summary>
    public double PlantOeePct { get; set; }

    /// <summary>
    /// 全厂平均合格率（百分比，0～100）。
    /// 等于所有机器合格率的算术平均值。
    /// </summary>
    public double PlantGoodRatePct { get; set; }

    /// <summary>今日全厂总注射次数（所有机器累加）</summary>
    public int TotalShotsToday { get; set; }

    /// <summary>全厂当前活动报警总数（所有机器未确认报警数量之和）</summary>
    public int ActiveAlarms { get; set; }

    /// <summary>各台机器的详细状态列表，用于看板列表和地图渲染</summary>
    public List<MachineStatusDto> Machines { get; set; } = new();

    /// <summary>本次数据更新时间（UTC），前端用于显示"最后更新于 X 秒前"</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
