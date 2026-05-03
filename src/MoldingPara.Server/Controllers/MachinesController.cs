using Microsoft.AspNetCore.Mvc;
using MoldingPara.Server.Services;
using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Controllers;

/// <summary>
/// 注塑机 REST API 控制器，提供机器状态和周期数据的 HTTP 查询接口。
/// 路由前缀：/api/machines
///
/// 此控制器供前端看板（Blazor/React 等）通过 HTTP GET 请求查询数据，
/// 与 SignalR 推送形成补充：
///   - SignalR：实时推送新数据（毫秒级）
///   - REST API：页面初始加载时查询历史快照
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class MachinesController : ControllerBase
{
    private readonly MachineRegistry _registry; // 机器状态注册表（内存存储）
    private readonly CycleStore _cycleStore;    // 周期数据缓冲区（内存存储）

    /// <summary>构造函数，通过 DI 注入机器注册表和周期存储服务</summary>
    public MachinesController(MachineRegistry registry, CycleStore cycleStore)
    {
        _registry = registry;
        _cycleStore = cycleStore;
    }

    /// <summary>
    /// GET /api/machines
    /// 获取所有已注册注塑机的当前状态列表。
    /// 用于工厂概览页初始加载时渲染机器状态列表。
    /// </summary>
    /// <returns>所有机器状态的 JSON 数组</returns>
    [HttpGet]
    public ActionResult<List<MachineStatusDto>> GetAll()
        => _registry.GetAll();

    /// <summary>
    /// GET /api/machines/{machineId}
    /// 获取指定机器的详细状态信息。
    /// 用于机器详情页初始加载。若机器 ID 不存在，返回 404 Not Found。
    /// </summary>
    /// <param name="machineId">机器编号，例如 "IMM-01"</param>
    /// <returns>机器状态 DTO，或 404</returns>
    [HttpGet("{machineId}")]
    public ActionResult<MachineStatusDto> GetOne(string machineId)
    {
        var machine = _registry.GetMachine(machineId);
        return machine == null ? NotFound() : Ok(machine);
    }

    /// <summary>
    /// GET /api/machines/{machineId}/cycles?count=50
    /// 获取指定机器最近的 N 条注射周期数据（最新的排在前面）。
    /// 用于机器详情页的趋势图和周期数据表格初始加载。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="count">返回条数，默认 50 条，最大受 CycleStore 缓冲大小限制（200 条）</param>
    /// <returns>最近 count 条周期数据的 JSON 数组</returns>
    [HttpGet("{machineId}/cycles")]
    public ActionResult<List<CycleDto>> GetRecentCycles(string machineId, [FromQuery] int count = 50)
        => _cycleStore.GetRecentCycles(machineId, count);

    /// <summary>
    /// GET /api/machines/overview
    /// 获取整个工厂的生产概况汇总（运行台数、OEE、合格率、总模次等）。
    /// 用于首页仪表盘初始加载，后续更新通过 SignalR 的 OnPlantOverviewUpdated 推送。
    /// </summary>
    /// <returns>工厂总览 DTO，包含汇总统计和所有机器列表</returns>
    [HttpGet("overview")]
    public ActionResult<PlantOverviewDto> GetOverview()
        => _registry.GetPlantOverview();
}
