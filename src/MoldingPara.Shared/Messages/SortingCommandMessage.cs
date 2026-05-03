namespace MoldingPara.Shared.Messages;

/// <summary>
/// 产品分拣命令消息，由边缘代理或中心服务器通过 MQTT 发送给注塑机控制器。
/// 注塑机收到此命令后，在顶出产品时将其引导至指定的分拣料仓（合格/可疑/废品）。
/// 命令必须在产品顶出前送达，因此对延迟要求极高（通常需在 200ms 内执行）。
/// </summary>
public class SortingCommandMessage
{
    /// <summary>命令唯一标识符（自动生成 GUID），用于确认和去重</summary>
    public string MessageId { get; set; } = Guid.NewGuid().ToString();

    /// <summary>目标注塑机编号，例如 "IMM-01"</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>对应的注射周期 ID，确保分拣命令与具体产品一一对应</summary>
    public long CycleId { get; set; }

    /// <summary>
    /// 目标料仓编号：
    /// 1 = 合格品仓（Good）
    /// 2 = 废品仓（Scrap）
    /// 3 = 可疑品仓（Suspect，待人工复检）
    /// </summary>
    public int BinTarget { get; set; } = 1;

    /// <summary>质量决策结果字符串："Good"、"Suspect" 或 "Scrap"</summary>
    public string Decision { get; set; } = "Good";

    /// <summary>
    /// 顶出延迟时间（毫秒）：从命令发出到机器执行顶出动作之间的等待时间。
    /// 默认 200ms，为机械动作预留响应余量。
    /// </summary>
    public int EjectionDelayMs { get; set; } = 200;

    /// <summary>
    /// 是否需要立即停机：当检测到严重缺陷（如传感器断线、极端超差）时置为 true，
    /// 要求机器在本次顶出后暂停生产，等待人工处理。
    /// </summary>
    public bool RequiresStop { get; set; }

    /// <summary>命令发出方标识，例如 "EdgeAgent-EDGE-SERVER01" 或 "CentralServer"</summary>
    public string IssuedBy { get; set; } = string.Empty;

    /// <summary>命令签发时间（UTC），用于审计追溯和延迟分析</summary>
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;
}
