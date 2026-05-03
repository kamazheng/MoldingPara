using Microsoft.AspNetCore.Mvc;
using MoldingPara.Server.Services;
using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Controllers;

/// <summary>
/// 看板专用 REST API 控制器，提供面向仪表盘视图的聚合数据接口。
/// 路由前缀：/api/dashboard
///
/// 与 MachinesController 的区别：
///   MachinesController 提供单机器操作（查询/订阅特定机器）
///   DashboardController 提供跨机器的聚合视图（总览、全厂最新周期等）
///
/// 使用场景：前端大屏看板和移动端概览页的初始数据加载。
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class DashboardController : ControllerBase
{
    private readonly MachineRegistry _registry; // 机器状态注册表
    private readonly CycleStore _cycleStore;    // 周期数据缓冲区

    /// <summary>构造函数，通过 DI 注入所需服务</summary>
    public DashboardController(MachineRegistry registry, CycleStore cycleStore)
    {
        _registry = registry;
        _cycleStore = cycleStore;
    }

    /// <summary>
    /// GET /api/dashboard/overview
    /// 获取工厂生产总览数据，包含：
    ///   - 机器总数及各状态台数（运行/故障/空闲）
    ///   - 全厂平均 OEE 和合格率
    ///   - 今日总模次和活动报警数
    ///   - 所有机器的状态列表
    /// 看板首屏加载时调用，后续通过 SignalR 自动推送增量更新。
    /// </summary>
    /// <returns>工厂总览 DTO</returns>
    [HttpGet("overview")]
    public ActionResult<PlantOverviewDto> GetOverview()
        => _registry.GetPlantOverview();

    /// <summary>
    /// GET /api/dashboard/recent-cycles?count=20
    /// 获取所有机器各自最近的周期数据（混合列表，不区分机器）。
    /// 用于看板首页的"最新生产动态"滚动列表，展示全厂最近完成的注射周期。
    /// </summary>
    /// <param name="count">每台机器返回的最近周期数，默认 20 条。
    /// 例如：10 台机器 × 20 条 = 最多返回 200 条数据</param>
    /// <returns>所有机器最近周期数据的混合列表</returns>
    [HttpGet("recent-cycles")]
    public ActionResult<List<CycleDto>> GetRecentCycles([FromQuery] int count = 20)
        => _cycleStore.GetAllRecentCycles(count);
}
