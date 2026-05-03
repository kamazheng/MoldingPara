using MoldingPara.Simulator.Configuration;

namespace MoldingPara.Simulator.Simulation;

/// <summary>
/// 计划故障注入器。
/// 根据预先配置的故障计划表（ScheduledFaultConfig 列表），在指定的模次范围内触发特定类型的故障。
///
/// 工作原理：
///   1. LoadSchedule() 加载故障计划，将每条配置转换为内部 ActiveFault 记录（含起止模次和概率）
///   2. 每模次调用 GetFaultStateForShot() 检查当前模次是否命中任何故障窗口
///   3. 如果命中，按配置的概率随机决定是否真正触发（支持非必然性故障）
///   4. 如果触发，调用 BuildFaultState() 构建对应故障类型的参数偏差定义
///
/// 支持的故障类型（每种故障对压力曲线有独特的形态特征）：
///   ShortShot   — 短射：压力极低（60%），充填缓慢（150%时间），峰值只有正常的 35%
///   Flash       — 飞边：压力超高（135%），充填快（75%时间），分型面撑开
///   SinkMark    — 缩痕：压力略低（85%），外观凹陷，保压不足
///   GateStringing — 拉丝：压力略低（95%），叠加 15% 随机噪声，浇口拉丝
///   Splay       — 银纹：压力略高（105%），高频噪声，充填快，水分或气体导致
///   Warpage     — 翘曲：压力偏低（92%），充填稍慢（110%时间），热不均匀
///   SensorFailure — 传感器故障：完全掉线，返回全零压力曲线
///   OverPacking — 过保压：压力极高（145%），充填快（80%时间），零件超重有毛边
/// </summary>
public class FaultInjector
{
    /// <summary>随机数生成器，用于按概率决定是否触发故障</summary>
    private readonly Random _rng;

    /// <summary>已加载的活跃故障计划列表（从配置文件转换而来）</summary>
    private readonly List<ActiveFault> _activeFaults = new();

    /// <summary>
    /// 构造函数。
    /// </summary>
    /// <param name="seed">随机种子，保证多次运行的可复现性（建议每台机器使用不同种子）</param>
    public FaultInjector(int seed = 999)
    {
        _rng = new Random(seed);
    }

    /// <summary>
    /// 加载故障计划配置（通常在机器启动时调用一次）。
    /// 将每条 ScheduledFaultConfig 配置转换为内部 ActiveFault 记录，
    /// 计算结束模次（EndShot = StartShot + DurationShots）并存入列表。
    /// </summary>
    /// <param name="schedule">从 appsettings.json 读取的故障计划列表</param>
    /// <param name="totalShots">预计总模次数（当前未使用，预留用于未来的按比例随机故障）</param>
    public void LoadSchedule(List<ScheduledFaultConfig> schedule, int totalShots = 10000)
    {
        _activeFaults.Clear(); // 清空旧的故障计划（支持热重载）
        foreach (var cfg in schedule)
        {
            _activeFaults.Add(new ActiveFault
            {
                Scenario  = cfg.Scenario,                              // 故障类型名称
                StartShot = cfg.StartShot,                             // 故障开始模次
                EndShot   = cfg.StartShot + cfg.DurationShots,         // 故障结束模次（不含）
                Probability = cfg.Probability                          // 每模次触发概率（0~1）
            });
        }
    }

    /// <summary>
    /// 为指定模次查询应激活的故障状态。
    /// 遍历所有已加载的故障计划，找到当前模次命中的故障窗口：
    ///   - 如果模次在 [StartShot, EndShot) 范围内，以 Probability 的概率触发
    ///   - 如果触发，返回对应故障类型的详细状态（含压力乘数等）
    ///   - 如果没有任何故障命中，返回"无故障"状态
    /// 注意：多个故障计划可能重叠，当前实现以第一个命中的为准（先到先得）。
    /// </summary>
    /// <param name="shotNumber">当前模次编号（从 1 开始）</param>
    /// <returns>本模次的故障状态；IsActive=false 表示正常模次</returns>
    public FaultState GetFaultStateForShot(int shotNumber)
    {
        foreach (var fault in _activeFaults)
        {
            // 检查当前模次是否在故障窗口内
            if (shotNumber >= fault.StartShot && shotNumber < fault.EndShot)
            {
                // 按概率随机决定是否触发（模拟非确定性故障，如偶发性短射）
                if (_rng.NextDouble() <= fault.Probability)
                    return BuildFaultState(fault.Scenario); // 触发：返回具体故障参数
            }
        }
        // 无故障命中：返回正常状态
        return new FaultState { Scenario = "None", IsActive = false };
    }

    /// <summary>
    /// 根据故障场景名称构建详细的故障状态参数。
    /// 每种故障类型对应一组经过工艺分析确定的压力曲线变形参数：
    ///   PressureMultiplier     — 整体压力缩放系数（乘以标称压力）
    ///   FillTimeMultiplier     — 充填时间缩放系数（乘以标称充填时间）
    ///   PeakPressureOverridePct — 峰值压力强制覆盖百分比（0=不覆盖）
    ///   AddNoiseFactor         — 附加随机噪声强度（0=不加额外噪声）
    ///   SensorDropout          — 传感器完全失效标志
    /// </summary>
    /// <param name="scenario">故障场景名称（区分大小写）</param>
    /// <returns>含完整偏差参数的 FaultState 对象</returns>
    private static FaultState BuildFaultState(string scenario) => scenario switch
    {
        // ===== 短射（ShortShot）=====
        // 熔体未完全充满型腔，通常因注射压力或速度不足、材料温度过低、流道堵塞等引起。
        // 特征：压力极低（仅 60%），充填缓慢（需 1.5 倍时间），峰值仅达正常的 35%。
        "ShortShot" => new FaultState
        {
            Scenario               = "ShortShot",
            IsActive               = true,
            PressureMultiplier     = 0.60f,    // 型腔压力仅为正常的 60%（熔体未到达传感器）
            FillTimeMultiplier     = 1.5f,     // 充填时间延长 50%（熔体流动受阻，速度慢）
            PeakPressureOverridePct = 35f      // 峰值强制为正常的 35%（严重短料）
        },

        // ===== 飞边（Flash）=====
        // 熔体从分型面或型腔边缘溢出，形成薄片状毛刺。通常因压力过高、锁模力不足或模具损伤引起。
        // 特征：压力超高（135%），充填极快（75%时间，分型面被撑开，流阻变小）。
        "Flash" => new FaultState
        {
            Scenario           = "Flash",
            IsActive           = true,
            PressureMultiplier = 1.35f,     // 压力超过正常的 135%（过度注射，熔体溢出）
            FillTimeMultiplier = 0.75f,     // 充填时间缩短至 75%（分型面撑开后流阻降低）
        },

        // ===== 缩痕（SinkMark）=====
        // 制品表面出现凹陷，通常因保压不足、冷却速率不均、壁厚变化处补缩不足引起。
        // 特征：压力略低（85%），主要体现在保压阶段的参数（详见 MachineParameterGenerator）。
        "SinkMark" => new FaultState
        {
            Scenario           = "SinkMark",
            IsActive           = true,
            PressureMultiplier = 0.85f,     // 压力略低（保压不足导致补缩量不够）
            FillTimeMultiplier = 1.0f       // 充填时间正常（缺陷主要发生在保压冷却阶段）
        },

        // ===== 浇口拉丝（GateStringing）=====
        // 开模时浇口处熔体拉成细丝，通常因喷嘴温度过高或保压切断时机不当引起。
        // 特征：压力略低（95%），保压阶段压力信号不稳定（AddNoiseFactor = 0.15）。
        "GateStringing" => new FaultState
        {
            Scenario           = "GateStringing",
            IsActive           = true,
            PressureMultiplier = 0.95f,     // 压力略低（浇口过早开放，压力泄漏）
            AddNoiseFactor     = 0.15f      // 保压阶段压力不稳定（浇口拉丝导致间歇性泄压）
        },

        // ===== 银纹（Splay）=====
        // 制品表面出现银白色条纹，通常因材料含水分、挥发性气体或剪切过热引起。
        // 特征：压力略高（105%），高频噪声（气体扰动），充填略快（剪切热降低黏度）。
        "Splay" => new FaultState
        {
            Scenario           = "Splay",
            IsActive           = true,
            PressureMultiplier = 1.05f,     // 压力略超（剪切热使黏度降低，充填更容易）
            AddNoiseFactor     = 0.08f,     // 高频压力波动（气泡在熔体中压缩/膨胀）
            FillTimeMultiplier = 0.9f       // 充填略快（气体存在降低了流动阻力）
        },

        // ===== 翘曲（Warpage）=====
        // 制品冷却后发生弯曲变形，通常因模温不均、保压分布不均或材料结晶度差异引起。
        // 特征：压力偏低（92%），充填略慢（110%时间），主要通过参数层的温度偏高体现。
        "Warpage" => new FaultState
        {
            Scenario           = "Warpage",
            IsActive           = true,
            PressureMultiplier = 0.92f,     // 压力略低（模温不均导致局部流阻增大）
            FillTimeMultiplier = 1.1f       // 充填略慢（高温区黏度高，填充不平衡）
        },

        // ===== 传感器故障（SensorFailure）=====
        // 模腔压力传感器完全失效（断线、短路或调理器故障），输出全零信号。
        // 特征：压力曲线全为零（见 CavityPressureGenerator.GenerateDropoutCurve）。
        "SensorFailure" => new FaultState
        {
            Scenario      = "SensorFailure",
            IsActive      = true,
            SensorDropout = true            // 触发全零曲线生成（模拟传感器断线）
        },

        // ===== 过保压（OverPacking）=====
        // 充填后保持过高压力，导致制品超重、有残余内应力或飞边。通常因 V/P 切换点设置不当引起。
        // 特征：压力极高（145%），充填极快（80%时间），垫量极小（螺杆过度推进）。
        "OverPacking" => new FaultState
        {
            Scenario           = "OverPacking",
            IsActive           = true,
            PressureMultiplier = 1.45f,     // 压力超高（过度充填，型腔被强行压实）
            FillTimeMultiplier = 0.8f       // 充填快（高压使材料快速充满）
        },

        // ===== 未知故障场景 =====
        // 如果配置了未知的故障名称，按无故障处理（避免系统异常）
        _ => new FaultState { Scenario = "None", IsActive = false }
    };

    /// <summary>
    /// 内部类：活跃故障计划记录。
    /// 存储从配置转换后的故障计划，含故障场景、起止模次和触发概率。
    /// 仅在 FaultInjector 内部使用，不对外暴露。
    /// </summary>
    private class ActiveFault
    {
        /// <summary>故障场景名称（如 "ShortShot"、"Flash" 等）</summary>
        public string Scenario { get; set; } = string.Empty;

        /// <summary>故障开始触发的模次编号（含，即从该模次起可能触发）</summary>
        public int StartShot { get; set; }

        /// <summary>故障结束的模次编号（不含，即达到此模次后不再触发）</summary>
        public int EndShot { get; set; }

        /// <summary>每模次触发故障的概率（0.0 ~ 1.0）。1.0 = 必触发，0.5 = 50% 概率</summary>
        public double Probability { get; set; } = 1.0;
    }
}
