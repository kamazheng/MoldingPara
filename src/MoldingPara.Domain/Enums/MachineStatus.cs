namespace MoldingPara.Domain.Enums;

/// <summary>
/// 注塑机运行状态枚举。
/// 描述机器当前所处的运行状态，用于HMI显示、报警判断和调度决策。
/// </summary>
public enum MachineStatus
{
    /// <summary>未知状态，刚上线或通信尚未建立时的初始值。</summary>
    Unknown = 0,

    /// <summary>空闲：机器已就绪但未在生产，等待启动指令。</summary>
    Idle = 1,

    /// <summary>运行中：机器正在正常自动生产注塑周期。</summary>
    Running = 2,

    /// <summary>警告：机器仍在运行但出现需要关注的异常（如温度偏差、参数漂移）。</summary>
    Warning = 3,

    /// <summary>故障：机器因硬件或工艺错误停机，需要人工处理后才能恢复。</summary>
    Fault = 4,

    /// <summary>维护中：机器处于计划保养或维修状态，暂停生产。</summary>
    Maintenance = 5,

    /// <summary>离线：边缘代理无法与机器通信，可能是网络断开或机器断电。</summary>
    Offline = 6
}

/// <summary>
/// 注塑机操作模式枚举。
/// 表示机器由谁控制以及自动化程度，影响质量评估和报警响应策略。
/// </summary>
public enum MachineMode
{
    /// <summary>全自动模式：机器按程序连续运行，无需人工干预每个周期。</summary>
    Auto = 0,

    /// <summary>半自动模式：每个注塑周期需要人工确认才开始下一模。</summary>
    SemiAuto = 1,

    /// <summary>手动模式：操作员手动控制每个动作步骤，常用于调试。</summary>
    Manual = 2,

    /// <summary>设置模式：技术人员正在调整工艺参数或进行试模，生产数据不计入统计。</summary>
    Setup = 3
}
