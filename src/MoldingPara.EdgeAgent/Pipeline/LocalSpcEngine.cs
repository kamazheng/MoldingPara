using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Interfaces;

namespace MoldingPara.EdgeAgent.Pipeline;

/// <summary>
/// 本地 SPC（统计过程控制）引擎，在边缘节点独立运行，无需网络连接。
/// 功能：为每台机器的每个关键参数维护一个滚动历史数据队列，
/// 每个新周期数据进来时检查是否触发 SPC 控制规则。
///
/// 当前实现：简化版 SPC Rule 1（超出 ±3σ 控制限）。
/// 算法流程：
///   1. 将新值加入该参数的滚动队列（超过窗口大小时丢弃最旧的值）
///   2. 当积累足够数据（≥20 个点）时，计算滚动均值和标准差
///   3. 若最新值偏离均值超过 3σ，触发 SPC Rule 1 报警
/// </summary>
public class LocalSpcEngine
{
    private readonly ISpcCalculator _spcCalculator;   // SPC 计算器（用于生成控制图）
    private readonly int _windowSize;                  // 滚动窗口大小（保留最近 N 个数据点）
    private readonly ILogger<LocalSpcEngine> _logger; // 日志记录器

    // 双层字典：machineId → (参数名 → 滚动数据队列)
    // Queue 采用先进先出，超出窗口大小时自动淘汰最旧数据
    private readonly Dictionary<string, Dictionary<string, Queue<double>>> _paramBuffers = new();

    // 预计算的控制图缓存，machineId → (参数名 → 控制图对象)，定期更新
    private readonly Dictionary<string, Dictionary<string, ControlChart>> _controlCharts = new();

    /// <summary>
    /// 构造函数，注入 SPC 计算器、滚动窗口大小和日志器。
    /// </summary>
    /// <param name="spcCalculator">用于计算控制图参数（UCL/LCL/Cp/Cpk）的服务</param>
    /// <param name="windowSize">滚动窗口大小，即保留最近多少个周期的数据</param>
    /// <param name="logger">日志记录器</param>
    public LocalSpcEngine(ISpcCalculator spcCalculator, int windowSize, ILogger<LocalSpcEngine> logger)
    {
        _spcCalculator = spcCalculator;
        _windowSize = windowSize;
        _logger = logger;
    }

    /// <summary>
    /// 将新的注射周期数据加入滚动缓冲区，并立即检查是否触发 SPC 报警。
    /// 对周期中所有关键参数（注射压力、模温、缓冲垫量、各型腔峰值压力等）都进行检查。
    /// </summary>
    /// <param name="cycle">刚完成的注射周期数据</param>
    /// <returns>本次检查触发的所有 SPC 报警列表（正常时为空列表）</returns>
    public List<SpcAlarm> AddCycleAndCheck(InjectionCycle cycle)
    {
        var alarms = new List<SpcAlarm>();
        string machineId = cycle.MachineId;

        // 确保此机器的参数缓冲字典已初始化
        if (!_paramBuffers.ContainsKey(machineId))
            _paramBuffers[machineId] = new Dictionary<string, Queue<double>>();

        // 从周期对象中提取所有需要监控的参数值（键值对形式）
        var parameters = ExtractParameters(cycle);

        foreach (var (paramName, value) in parameters)
        {
            // 获取或创建此参数的滚动队列
            var buffer = GetOrCreateBuffer(machineId, paramName);

            // 新值入队
            buffer.Enqueue(value);
            // 队列超出窗口大小时，淘汰最旧的值（保持固定窗口）
            if (buffer.Count > _windowSize)
                buffer.Dequeue();

            // 数据点不足 20 个时不做 SPC 检查（统计量不稳定，结论无意义）
            if (buffer.Count >= 20)
            {
                var values = buffer.ToList();

                // ── SPC Rule 1：超出 ±3σ 控制限检测 ────────────────────────────────
                // 计算滚动均值
                double mean = values.Average();
                // 计算样本标准差（除以 N-1，使用无偏估计）
                double stdDev = Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));

                // 若标准差有效（不为零）且当前值偏离均值超过 3σ，触发报警
                if (stdDev > 0 && Math.Abs(value - mean) > 3 * stdDev)
                {
                    alarms.Add(new SpcAlarm
                    {
                        MachineId     = machineId,
                        ParameterName = paramName,
                        Rule          = Domain.Enums.SpcRuleViolation.Rule1_BeyondControlLimit, // Rule 1：超控制限
                        Description   = $"{paramName} beyond 3-sigma: value={value:F3}, mean={mean:F3}, sigma={stdDev:F3}",
                        DetectedAt    = DateTimeOffset.UtcNow
                    });
                }
            }
        }

        return alarms;
    }

    /// <summary>
    /// 获取指定机器和参数的控制图对象（包含 UCL/LCL/Cp/Cpk 等统计指标）。
    /// 当缓冲区数据不足 20 个时返回 null（数据量太少，统计无意义）。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="paramName">参数名称，例如 "InjectionPressure"</param>
    /// <returns>控制图对象，或 null（数据不足时）</returns>
    public ControlChart? GetControlChart(string machineId, string paramName)
    {
        if (_paramBuffers.TryGetValue(machineId, out var buffers) &&
            buffers.TryGetValue(paramName, out var buffer) &&
            buffer.Count >= 20)
        {
            // 调用 SPC 计算器，从历史数据计算完整控制图
            return _spcCalculator.Calculate(machineId, paramName, buffer.ToList(),
                double.MaxValue, double.MinValue);
        }
        return null;
    }

    /// <summary>
    /// 私有辅助方法：获取或创建指定机器某参数的滚动数据队列。
    /// 若该参数的队列不存在，则先创建一个空队列再返回。
    /// </summary>
    private Queue<double> GetOrCreateBuffer(string machineId, string paramName)
    {
        if (!_paramBuffers[machineId].ContainsKey(paramName))
            _paramBuffers[machineId][paramName] = new Queue<double>();
        return _paramBuffers[machineId][paramName];
    }

    /// <summary>
    /// 私有辅助方法：从注射周期对象中提取所有需要 SPC 监控的参数值。
    /// 包括机器工艺参数（注射压力、模温等）和各型腔的峰值压力/充填时间。
    /// </summary>
    /// <param name="cycle">注射周期对象</param>
    /// <returns>参数名→参数值的字典，用于逐个进行 SPC 检查</returns>
    private static Dictionary<string, double> ExtractParameters(InjectionCycle cycle)
    {
        var p = cycle.Parameters;
        // 提取主要机器工艺参数
        var result = new Dictionary<string, double>
        {
            ["InjectionPressure"] = p.InjectionPressureActualBar,  // 注射压力（Bar）
            ["PackingPressure"]   = p.PackingPressureActualBar,     // 保压压力（Bar）
            ["PackingTime"]       = p.PackingTimeActualS,           // 保压时间（秒）
            ["CoolingTime"]       = p.CoolingTimeActualS,           // 冷却时间（秒）
            ["Cushion"]           = p.CushionPositionMm,            // 缓冲垫量（mm）
            ["NozzleTemp"]        = p.NozzleTempActualDegC,         // 喷嘴温度（℃）
            ["CycleTime"]         = cycle.CycleTimeSeconds,         // 周期时间（秒）
            ["ShotWeight"]        = p.ShotWeightActualG             // 注射重量（克）
        };

        // 追加各型腔的峰值压力和充填时间（按型腔编号区分，例如 "Cavity1PeakPressure"）
        foreach (var cav in cycle.CavityPressures)
        {
            result[$"Cavity{cav.CavityNumber}PeakPressure"] = cav.Features.PeakPressureBar;  // 型腔峰值压力（Bar）
            result[$"Cavity{cav.CavityNumber}FillTime"]     = cav.Features.FillTimeMs;         // 型腔充填时间（ms）
        }

        return result;
    }
}
