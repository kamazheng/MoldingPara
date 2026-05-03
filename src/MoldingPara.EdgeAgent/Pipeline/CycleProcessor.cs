using System.Text.Json;
using Microsoft.Extensions.Options;
using MoldingPara.Domain.Entities;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.Quality;
using MoldingPara.Domain.Enums;
using MoldingPara.Domain.Interfaces;
using MoldingPara.Domain.Services;
using MoldingPara.EdgeAgent.Configuration;

namespace MoldingPara.EdgeAgent.Pipeline;

/// <summary>
/// 注射周期核心处理管线，是边缘代理的"大脑"。
/// 每当收到一个新的注射周期消息时，依次执行：
///   1. 解析 JSON 消息，重建 InjectionCycle 领域对象
///   2. 质量评估：与预配置的参数限值对比，判定合格/可疑/废品
///   3. SPC 检查：更新滚动统计窗口，检测过程漂移或失控趋势
///   4. 生成分拣命令：告诉机器把这个产品放入哪个料仓
///
/// 设计目标：
///   - 完全在本地运行，无网络依赖（断网不影响质量判定）
///   - 全流程在 50ms 以内完成（不延误下一个注射周期）
///   - 失败时 Fail-Safe：宁可判可疑，不漏掉真正的废品
/// </summary>
public class CycleProcessor
{
    private readonly ICavityPressureAnalyzer _pressureAnalyzer;  // 型腔压力曲线分析器
    private readonly IQualityEvaluator _qualityEvaluator;        // 质量评估器（本地限值比较）
    private readonly LocalSpcEngine _spcEngine;                   // 本地 SPC 统计引擎
    private readonly EdgeAgentConfig _config;                     // 边缘代理配置
    private readonly ILogger<CycleProcessor> _logger;            // 日志记录器

    // 每台机器的监控配置（从服务器下发或使用默认值），machineId → 配置
    private readonly Dictionary<string, ProcessMonitoringConfig> _monitoringConfigs = new();

    // 每台机器每个型腔的参考曲线缓存，machineId → (型腔号 → (时间数组, 压力数组))
    private readonly Dictionary<string, Dictionary<int, (float[] Times, float[] Pressures)>> _referenceCurves = new();

    /// <summary>
    /// 构造函数，通过 DI 容器注入所有依赖服务。
    /// </summary>
    public CycleProcessor(
        ICavityPressureAnalyzer pressureAnalyzer,
        IQualityEvaluator qualityEvaluator,
        LocalSpcEngine spcEngine,
        IOptions<EdgeAgentConfig> config,
        ILogger<CycleProcessor> logger)
    {
        _pressureAnalyzer = pressureAnalyzer;
        _qualityEvaluator = qualityEvaluator;
        _spcEngine = spcEngine;
        _config = config.Value;
        _logger = logger;
    }

    /// <summary>
    /// 处理来自 MQTT 的注射周期完成消息，返回质量决策和分拣命令。
    /// 这是整个边缘代理最核心的方法，目标执行时间小于 50ms。
    /// 若处理过程抛出异常，会返回"可疑"状态的降级结果（Fail-Safe 设计）。
    /// </summary>
    /// <param name="machineId">发来消息的注塑机编号</param>
    /// <param name="messageJson">CycleCompletedMessage 的 JSON 字符串</param>
    /// <returns>质量决策（合格/可疑/废品）和对应的分拣命令（目标料仓）</returns>
    public (QualityDecision decision, SortingCommand command) ProcessCycleMessage(string machineId, string messageJson)
    {
        // 开始计时，用于监控处理耗时是否超过 50ms 目标
        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            // ── 步骤1：解析 JSON 消息，重建领域对象 ───────────────────────────────
            var msg = JsonSerializer.Deserialize<JsonElement>(messageJson);
            var cycle = BuildCycleFromMessage(machineId, msg);

            // 获取此机器的监控配置（优先使用已下发配置，否则使用内置默认配置）
            var config = _monitoringConfigs.GetValueOrDefault(machineId)
                         ?? CreateDefaultMonitoringConfig(machineId);

            // ── 步骤2：质量评估（目标 < 10ms）────────────────────────────────────
            // 将所有工艺参数与配置的规格上下限逐一比较，找出所有违规项
            var decision = _qualityEvaluator.Evaluate(cycle, config);

            // ── 步骤3：SPC 统计过程控制检查（本地滚动窗口）────────────────────────
            if (_config.EnableLocalSpc)
            {
                var spcAlarms = _spcEngine.AddCycleAndCheck(cycle);
                if (spcAlarms.Any())
                {
                    _logger.LogWarning("SPC violations on machine {MachineId}: {Count} alarm(s)",
                        machineId, spcAlarms.Count);
                    // 降级规则：若没有直接限值违规但有 SPC 报警，将结果从 Good 降为 Suspect
                    // （过程有失控趋势，但当前产品尚未超出规格限）
                    if (decision.Result == QualityResult.Good && spcAlarms.Any())
                        decision.Result = QualityResult.Suspect;
                }
            }

            // ── 步骤4：确定分拣目标料仓 ────────────────────────────────────────────
            // 根据质量结果映射到对应的料仓编号
            var sortingBin = decision.Result switch
            {
                QualityResult.Good    => SortingBin.Good,    // 合格品 → 1 号料仓
                QualityResult.Suspect => SortingBin.Suspect, // 可疑品 → 3 号料仓（待复检）
                _                     => SortingBin.Scrap    // 废品   → 2 号料仓
            };

            // 构建分拣命令对象
            var command = new SortingCommand
            {
                CycleId = cycle.CycleId,
                MachineId = machineId,
                Decision = decision.Result,
                BinTarget = sortingBin,
                IssuedAt = DateTimeOffset.UtcNow,
                EjectionDelay = TimeSpan.FromMilliseconds(_config.SortingCommandDelayMs),
                // 只有废品且传感器故障时才要求立即停机（最高级别响应）
                RequiresImmediateStop = decision.Result == QualityResult.Scrap
                    && decision.Violations.Any(v => v.ViolationType == ViolationType.SensorFault)
            };

            sw.Stop();
            // 耗时超过 50ms 时记录警告，供性能调优参考
            if (sw.ElapsedMilliseconds > 50)
                _logger.LogWarning("Cycle processing for {MachineId} took {Ms}ms (target: <50ms)", machineId, sw.ElapsedMilliseconds);
            else
                _logger.LogDebug("Cycle {CycleId} on {MachineId}: {Result} in {Ms}ms",
                    cycle.CycleId, machineId, decision.Result, sw.ElapsedMilliseconds);

            return (decision, command);
        }
        catch (Exception ex)
        {
            // ── 异常降级处理（Fail-Safe）────────────────────────────────────────────
            // 处理失败时不允许抛出异常中断生产流程，
            // 而是返回"可疑"结果，确保问题产品被隔离而不是误判为合格
            _logger.LogError(ex, "Error processing cycle for machine {MachineId}", machineId);
            var fallback = new QualityDecision
            {
                MachineId = machineId,
                Result = QualityResult.Suspect,          // 降级为可疑，不判合格
                Source = DecisionSource.EdgeAgent,
                DecidedBy = _config.AgentId,
                Notes = $"Processing error: {ex.Message}" // 记录错误原因
            };
            var cmd = new SortingCommand { MachineId = machineId, BinTarget = SortingBin.Suspect, Decision = QualityResult.Suspect };
            return (fallback, cmd);
        }
    }

    /// <summary>
    /// 从 MQTT 消息的 JSON 数据重建 InjectionCycle 领域对象。
    /// 依次提取：周期 ID、时间信息、全部机器参数、型腔压力特征。
    /// 若某个字段缺失，使用安全默认值（0 或当前时间）。
    /// </summary>
    /// <param name="machineId">机器编号</param>
    /// <param name="msg">已解析的 JSON 根元素</param>
    /// <returns>构建完成的 InjectionCycle 对象，可直接用于质量评估</returns>
    private InjectionCycle BuildCycleFromMessage(string machineId, JsonElement msg)
    {
        // 获取周期 ID，若消息中没有则用当前 Unix 时间戳作为唯一标识
        long cycleId = msg.TryGetProperty("CycleId", out var cidProp) ? cidProp.GetInt64() : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // 提取机器工艺参数（每个参数找不到时返回 0）
        var parameters = new MachineParameters
        {
            InjectionPressureActualBar     = GetDouble(msg, "InjectionPressureBar"),   // 注射压力（Bar）
            InjectionSpeedActualMmS        = GetDouble(msg, "InjectionSpeedMmS"),       // 注射速度（mm/s）
            PackingPressureActualBar       = GetDouble(msg, "PackingPressureBar"),       // 保压压力（Bar）
            PackingTimeActualS             = GetDouble(msg, "PackingTimeS"),             // 保压时间（秒）
            CoolingTimeActualS             = GetDouble(msg, "CoolingTimeS"),             // 冷却时间（秒）
            CushionPositionMm              = GetDouble(msg, "CushionMm"),                // 缓冲垫量（mm）
            NozzleTempActualDegC           = GetDouble(msg, "NozzleTempDegC"),           // 喷嘴温度（℃）
            MoldTempActualFixedDegC        = GetDouble(msg, "MoldTempFixedDegC"),        // 固定侧模温（℃）
            MoldTempActualMovingDegC       = GetDouble(msg, "MoldTempMovingDegC"),       // 移动侧模温（℃）
            ShotWeightActualG              = GetDouble(msg, "ShotWeightG"),              // 注射重量（克）
        };

        // 提取各型腔压力特征值（CavityFeatures 数组）
        var cavityPressures = new List<CavityPressureRecord>();
        if (msg.TryGetProperty("CavityFeatures", out var features) && features.ValueKind == JsonValueKind.Array)
        {
            foreach (var cavity in features.EnumerateArray())
            {
                int cavNum = cavity.TryGetProperty("CavityNumber", out var cn) ? cn.GetInt32() : 1;
                cavityPressures.Add(new CavityPressureRecord
                {
                    CavityNumber = cavNum,
                    Features = new CavityPressureFeatures
                    {
                        PeakPressureBar        = GetDouble(cavity, "PeakPressureBar"),       // 峰值压力（Bar）
                        TimeToPeakMs           = GetDouble(cavity, "TimeToPeakMs"),           // 到达峰值时间（ms）
                        AreaUnderCurveBarMs    = GetDouble(cavity, "AreaUnderCurveBarMs"),    // 曲线面积（Bar·ms）
                        FillTimeMs             = GetDouble(cavity, "FillTimeMs"),             // 充填时间（ms）
                        GateFreezingTimeMs     = GetDouble(cavity, "GateFreezingTimeMs")      // 浇口凝固时间（ms）
                    }
                });
            }
        }

        // 组装完整的 InjectionCycle 领域对象
        return new InjectionCycle
        {
            CycleId       = cycleId,
            MachineId     = machineId,
            CycleNumber   = msg.TryGetProperty("CycleNumber", out var cn2) ? cn2.GetInt32() : 0,
            CycleStartTime= msg.TryGetProperty("CycleStartTime", out var st) ? st.GetDateTimeOffset() : DateTimeOffset.UtcNow,
            CycleEndTime  = msg.TryGetProperty("CycleEndTime", out var et) ? et.GetDateTimeOffset() : DateTimeOffset.UtcNow,
            CycleTimeSeconds = GetDouble(msg, "CycleTimeSeconds"),
            MoldId        = msg.TryGetProperty("MoldId", out var mid) ? mid.GetString() ?? "" : "",
            Parameters    = parameters,
            CavityPressures = cavityPressures,
            ShiftId       = msg.TryGetProperty("ShiftId", out var sid) ? sid.GetString() ?? "" : ""
        };
    }

    /// <summary>
    /// 辅助方法：安全地从 JsonElement 中读取 double 值，字段不存在时返回 0。
    /// </summary>
    private static double GetDouble(JsonElement el, string prop)
        => el.TryGetProperty(prop, out var v) ? v.GetDouble() : 0;

    /// <summary>
    /// 更新指定机器的监控配置（从中心服务器通过 MQTT 下发时调用）。
    /// 更新后立即生效，下一个周期开始使用新的参数限值。
    /// </summary>
    /// <param name="machineId">要更新配置的机器编号</param>
    /// <param name="config">服务器下发的最新监控配置</param>
    public void UpdateMonitoringConfig(string machineId, ProcessMonitoringConfig config)
    {
        _monitoringConfigs[machineId] = config;
        _logger.LogInformation("Monitoring config updated for machine {MachineId}", machineId);
    }

    /// <summary>
    /// 创建内置默认监控配置。
    /// 当机器尚未从服务器获取到配置时使用，提供保守的默认值确保安全运行。
    /// 默认禁用曲线比较（需要先建立参考曲线），启用 SPC 和自动分拣。
    /// </summary>
    /// <param name="machineId">要创建默认配置的机器编号</param>
    /// <returns>带有保守默认值的监控配置对象</returns>
    private static ProcessMonitoringConfig CreateDefaultMonitoringConfig(string machineId)
    {
        return new ProcessMonitoringConfig
        {
            MachineId                   = machineId,
            ConfigName                  = "Default",
            CurveDeviationTolerancePct  = 15.0,   // 曲线偏差容忍度：15% 以内视为正常
            EnableSpcAlarms             = true,    // 启用 SPC 报警
            EnableCurveComparison       = false,   // 禁用曲线比较（需要先设置参考曲线才能启用）
            AutoSortingEnabled          = true     // 启用自动分拣
        };
    }
}
