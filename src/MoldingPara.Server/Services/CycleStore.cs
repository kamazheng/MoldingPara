using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Services;

/// <summary>
/// 注射周期数据内存环形缓冲区，为每台机器保存最近 N 条周期记录。
/// 用于实时看板展示最新生产数据（趋势图、合格率走势等）。
///
/// 设计说明：
///   - 使用 LinkedList 实现：从头部插入 O(1)，从尾部删除 O(1)，适合环形缓冲
///   - 每台机器独立维护缓冲区，最多保留 200 条（默认），旧数据自动淘汰
///   - 历史数据持久化（全量存储）计划存入数据库（future work），此处仅负责实时展示
///   - 线程安全：使用 ReaderWriterLockSlim 支持并发读写
/// </summary>
public class CycleStore
{
    // 双层结构：machineId → 周期数据双向链表（最新的排在链表头部）
    private readonly Dictionary<string, LinkedList<CycleDto>> _cycles = new();
    // 读写分离锁，允许多个仪表盘请求并发读取
    private readonly ReaderWriterLockSlim _lock = new();
    // 每台机器的最大缓冲条数，超出时自动删除最旧的记录
    private const int MaxCyclesPerMachine = 200;

    /// <summary>
    /// 将新完成的注射周期数据添加到对应机器的缓冲区头部。
    /// 若缓冲区已满（超过 MaxCyclesPerMachine），自动删除最旧的记录。
    /// </summary>
    /// <param name="cycle">刚完成的注射周期 DTO</param>
    public void AddCycle(CycleDto cycle)
    {
        _lock.EnterWriteLock();
        try
        {
            // 若此机器尚无缓冲区，初始化一个空链表
            if (!_cycles.ContainsKey(cycle.MachineId))
                _cycles[cycle.MachineId] = new LinkedList<CycleDto>();

            var list = _cycles[cycle.MachineId];
            list.AddFirst(cycle); // 新数据插入头部（最新的排在最前面）

            // 环形缓冲：超出容量时从尾部移除最旧数据
            while (list.Count > MaxCyclesPerMachine)
                list.RemoveLast();
        }
        finally { _lock.ExitWriteLock(); }
    }

    /// <summary>
    /// 获取指定机器最近的 N 条周期记录，按时间从新到旧排列。
    /// 用于机器详情页展示近期趋势数据（折线图、散点图等）。
    /// </summary>
    /// <param name="machineId">要查询的机器编号</param>
    /// <param name="count">返回条数，默认 50 条</param>
    /// <returns>最近 count 条周期数据列表（最新的在前），机器不存在时返回空列表</returns>
    public List<CycleDto> GetRecentCycles(string machineId, int count = 50)
    {
        _lock.EnterReadLock();
        try
        {
            if (!_cycles.ContainsKey(machineId)) return new List<CycleDto>();
            return _cycles[machineId].Take(count).ToList(); // Take() 从头部取，即最新数据
        }
        finally { _lock.ExitReadLock(); }
    }

    /// <summary>
    /// 获取所有机器各自最近的 N 条周期记录合并后的列表。
    /// 用于工厂概览页展示全厂最新生产动态（不区分机器）。
    /// </summary>
    /// <param name="countPerMachine">每台机器取最近几条，默认 10 条</param>
    /// <returns>所有机器最近周期数据的混合列表（顺序不保证）</returns>
    public List<CycleDto> GetAllRecentCycles(int countPerMachine = 10)
    {
        _lock.EnterReadLock();
        try
        {
            // 每台机器取前 countPerMachine 条，然后合并为一个列表
            return _cycles.Values.SelectMany(list => list.Take(countPerMachine)).ToList();
        }
        finally { _lock.ExitReadLock(); }
    }
}
