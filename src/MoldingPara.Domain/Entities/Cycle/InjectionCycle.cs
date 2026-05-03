using MoldingPara.Domain.Entities.Quality;

namespace MoldingPara.Domain.Entities.Cycle;

/// <summary>
/// 注塑周期聚合根（领域核心实体）。
/// 代表注塑机完成一次"合模→注射→保压→冷却→开模→顶出"完整循环的全部数据。
/// 每生产一个（或一组）零件就产生一条 InjectionCycle 记录。
/// 边缘代理对此对象进行质量评估，中心服务器存储并展示历史记录。
/// </summary>
public class InjectionCycle
{
    /// <summary>周期唯一ID，由模拟器或OPC-UA驱动器自增生成，全局唯一。</summary>
    public long CycleId { get; set; }

    /// <summary>机器ID，与 InjectionMachine.MachineId 对应，标识数据来自哪台注塑机。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>模具ID，标识本次生产使用的是哪套模具（对应 MoldInfo.MoldId）。</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>本次生产中的周期序号（从1开始累计），班次或订单内的流水号，方便追溯。</summary>
    public int CycleNumber { get; set; }

    /// <summary>周期开始时间（UTC），即合模动作开始的时刻。</summary>
    public DateTimeOffset CycleStartTime { get; set; }

    /// <summary>周期结束时间（UTC），即顶出动作完成、机械手取件后的时刻。</summary>
    public DateTimeOffset CycleEndTime { get; set; }

    /// <summary>总周期时间，单位：秒(s)。CycleEndTime - CycleStartTime 的秒数，是生产效率的关键指标。</summary>
    public double CycleTimeSeconds { get; set; }

    /// <summary>本次周期的机器工艺参数（设定值和实际值），如注射速度、料筒温度、保压压力等。</summary>
    public MachineParameters Parameters { get; set; } = new();

    /// <summary>各型腔的压力曲线记录列表。多穴模具每腔一条记录，单穴模具只有一条。</summary>
    public List<CavityPressureRecord> CavityPressures { get; set; } = new();

    /// <summary>各成型阶段的实际用时分解（合模、注射、保压、冷却、塑化、开模、顶出），单位均为ms。</summary>
    public CyclePhaseTimings PhaseTimings { get; set; } = new();

    /// <summary>边缘代理或服务器对本周期产出零件的质量判定结果（合格/可疑/废品）。评估完成前为null。</summary>
    public QualityDecision? QualityDecision { get; set; }

    /// <summary>分拣执行指令，包含分拣箱目标和顶出延迟时间。如果本周期尚未发出指令则为null。</summary>
    public SortingCommand? SortingCommand { get; set; }

    /// <summary>班次标识符（如"2025-A班"），用于按班次统计良品率和过程能力。</summary>
    public string ShiftId { get; set; } = string.Empty;

    /// <summary>操作员工号，记录本次生产由谁负责，便于问题追溯和绩效统计。</summary>
    public string OperatorId { get; set; } = string.Empty;
}
