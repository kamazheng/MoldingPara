using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Services;

/// <summary>
/// 注塑机状态内存注册表，维护所有机器的实时状态信息。
/// 数据来源：MQTT 心跳消息（更新在线状态）和周期完成消息（累计模次和合格率）。
///
/// 设计特点：
///   - 纯内存存储：查询时间 O(1)，适合高频仪表盘读取
///   - 读写分离锁（ReaderWriterLockSlim）：允许多个 Dashboard 请求并发读取，
///     写操作（MQTT 消息到来）独占锁，确保线程安全
///   - 单例生命周期：整个 Server 应用共享同一个注册表实例
/// </summary>
public class MachineRegistry
{
    // 机器状态字典：machineId → 最新状态 DTO
    private readonly Dictionary<string, MachineStatusDto> _machines = new();
    // 读写分离锁：并发读取时不互斥，写入时独占，比 lock 性能更高
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly ILogger<MachineRegistry> _logger;

    /// <summary>构造函数，注入日志记录器</summary>
    public MachineRegistry(ILogger<MachineRegistry> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// 更新指定机器的完整状态信息（来自 MQTT 状态消息或心跳消息）。
    /// 若机器已存在且新消息中今日总模次为 0，则保留现有的累计计数，
    /// 防止心跳消息（不含累计数据）覆盖历史统计数据。
    /// </summary>
    /// <param name="status">从 MQTT 消息解析得到的最新机器状态</param>
    public void UpdateMachine(MachineStatusDto status)
    {
        _lock.EnterWriteLock();
        try
        {
            if (_machines.TryGetValue(status.MachineId, out var existing))
            {
                // 保护累计计数：若新消息的模次为 0（如心跳消息），保留旧值
                if (status.TotalShotsToday == 0) status.TotalShotsToday = existing.TotalShotsToday;
            }
            _machines[status.MachineId] = status;
        }
        finally { _lock.ExitWriteLock(); }
    }

    /// <summary>
    /// 增量更新机器的生产计数（每完成一个注射周期调用一次）。
    /// 自动维护：总模次、合格模次、当前周期时间、最后生产时间、合格率。
    /// 若机器尚未注册，自动创建初始记录。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="qualityResult">本次质量结果："Good"、"Suspect" 或 "Scrap"</param>
    /// <param name="cycleTimeS">本次周期时间（秒）</param>
    public void IncrementShot(string machineId, string qualityResult, double cycleTimeS)
    {
        _lock.EnterWriteLock();
        try
        {
            // 若机器尚未注册，创建初始记录
            if (!_machines.ContainsKey(machineId))
                _machines[machineId] = new MachineStatusDto { MachineId = machineId, Status = "Running" };

            var m = _machines[machineId];
            m.TotalShotsToday++;                                  // 总模次 +1
            m.CurrentCycleTimeS = cycleTimeS;                    // 更新最新周期时间
            m.LastCycleTime = DateTimeOffset.UtcNow;             // 更新最后生产时间
            if (qualityResult == "Good") m.GoodShotsToday++;    // 仅合格品才计入 GoodShots
            // 重新计算合格率（百分比）
            m.GoodRatePct = m.TotalShotsToday > 0
                ? (double)m.GoodShotsToday / m.TotalShotsToday * 100
                : 100;
        }
        finally { _lock.ExitWriteLock(); }
    }

    /// <summary>
    /// 按机器 ID 获取单台机器的当前状态。
    /// 使用读锁（允许并发读），返回找不到时为 null。
    /// </summary>
    /// <param name="machineId">要查询的机器编号</param>
    /// <returns>机器状态 DTO，或 null（机器未注册时）</returns>
    public MachineStatusDto? GetMachine(string machineId)
    {
        _lock.EnterReadLock();
        try { return _machines.GetValueOrDefault(machineId); }
        finally { _lock.ExitReadLock(); }
    }

    /// <summary>
    /// 获取所有已注册机器的状态列表（副本），用于 API 返回完整机器列表。
    /// </summary>
    /// <returns>所有机器状态的列表快照</returns>
    public List<MachineStatusDto> GetAll()
    {
        _lock.EnterReadLock();
        try { return _machines.Values.ToList(); }
        finally { _lock.ExitReadLock(); }
    }

    /// <summary>
    /// 计算并返回整个工厂的生产概况汇总数据。
    /// 汇总内容：机器总数、各状态台数、平均 OEE、平均合格率、总模次、总报警数。
    /// 此方法会在每次机器状态变化时被调用（由 SignalR 广播触发），需高效执行。
    /// </summary>
    /// <returns>工厂总览 DTO，包含统计汇总和所有机器列表</returns>
    public PlantOverviewDto GetPlantOverview()
    {
        _lock.EnterReadLock();
        try
        {
            var machines = _machines.Values.ToList();
            int running  = machines.Count(m => m.Status == "Running"); // 运行中台数
            int faulted  = machines.Count(m => m.Status == "Fault");   // 故障台数
            double avgOee      = machines.Any() ? machines.Average(m => m.OeePct) : 0;
            double avgGoodRate = machines.Any() ? machines.Average(m => m.GoodRatePct) : 100;
            int totalShots     = machines.Sum(m => m.TotalShotsToday);
            int totalAlarms    = machines.Sum(m => m.ActiveAlarmCount);

            return new PlantOverviewDto
            {
                TotalMachines    = machines.Count,
                RunningMachines  = running,
                FaultMachines    = faulted,
                IdleMachines     = machines.Count - running - faulted, // 空闲 = 总数 - 运行 - 故障
                PlantOeePct      = avgOee,
                PlantGoodRatePct = avgGoodRate,
                TotalShotsToday  = totalShots,
                ActiveAlarms     = totalAlarms,
                Machines         = machines,
                UpdatedAt        = DateTimeOffset.UtcNow
            };
        }
        finally { _lock.ExitReadLock(); }
    }
}
