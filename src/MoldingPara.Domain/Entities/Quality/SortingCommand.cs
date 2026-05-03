using MoldingPara.Domain.Enums;

namespace MoldingPara.Domain.Entities.Quality;

/// <summary>
/// 分拣执行指令实体。
/// 边缘代理在完成质量判定后，将此指令通过MQTT发送给物理分拣机构（如气动拨叉、机械臂）。
/// 指令包含目标分拣箱编号、顶出延迟时间和紧急停机标志，
/// 确保每个零件在离开注塑机出料口时被正确分配到对应的箱子。
/// </summary>
public class SortingCommand
{
    /// <summary>指令唯一ID，持久化时自增生成，用于跟踪指令执行状态。</summary>
    public long Id { get; set; }

    /// <summary>对应的注塑周期ID（关联 InjectionCycle.CycleId），与质量决策一一对应。</summary>
    public long CycleId { get; set; }

    /// <summary>发出此指令的机器ID，分拣机构据此确认指令归属。</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>质量判定结果（合格/可疑/废品），决定零件应进入哪个分拣箱。</summary>
    public QualityResult Decision { get; set; }

    /// <summary>目标分拣箱编号（1=合格品箱，2=废品箱，3=可疑品箱），对应物理气缸的动作目标位。</summary>
    public SortingBin BinTarget { get; set; }

    /// <summary>指令下发时间戳（UTC），用于计算从质量决策到分拣指令的端到端延迟。</summary>
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>顶出延迟时间，默认200ms。从开模顶出动作开始到分拣机构动作之间的等待时间，
    /// 确保零件已完全脱离模具后分拣气缸才动作，避免干涉碰撞。</summary>
    public TimeSpan EjectionDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>是否需要立即停机。当发现严重缺陷（如传感器失效、连续废品率超阈值）时设为true，
    /// 边缘代理将向机器发送紧急停止信号，等待人工介入处理。</summary>
    public bool RequiresImmediateStop { get; set; }

    /// <summary>指令是否已被分拣机构执行。false=指令已下发但尚未确认执行；true=机构已反馈执行完成。</summary>
    public bool Executed { get; set; }

    /// <summary>指令实际执行完成的时间戳（UTC）。未执行时为null，执行后由机构反馈消息填充。</summary>
    public DateTimeOffset? ExecutedAt { get; set; }

    /// <summary>执行错误信息。执行成功时为空字符串；执行失败时记录错误原因（如"气缸超时未到位"）。</summary>
    public string ExecutionError { get; set; } = string.Empty;
}
