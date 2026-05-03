using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using MoldingPara.Domain.Enums;
using MoldingPara.Domain.Services;
using MoldingPara.EdgeAgent.Configuration;
using MoldingPara.EdgeAgent.Pipeline;
using Xunit;

namespace MoldingPara.EdgeAgent.Tests;

/// <summary>
/// CycleProcessor 集成测试：验证从 JSON 消息到质量决策和分拣命令的端到端流程。
/// 测试覆盖：正常合格、废品判定、异常降级（Fail-Safe）三个核心场景。
/// </summary>
public class CycleProcessorTests
{
    /// <summary>创建一个预配置的 CycleProcessor 实例，用于测试</summary>
    private static CycleProcessor CreateProcessor()
    {
        var analyzer = new CavityPressureAnalyzer();
        var evaluator = new LocalQualityEvaluator(Mock.Of<ILogger<LocalQualityEvaluator>>());
        var spcCalc = new SpcCalculator();
        var spcEngine = new LocalSpcEngine(spcCalc, 50, Mock.Of<ILogger<LocalSpcEngine>>());
        var config = new EdgeAgentConfig
        {
            AgentId = "TEST-AGENT",
            AssignedMachines = new List<string> { "IMM-001" },
            EnableAutoSorting = true,
            EnableLocalSpc = false // 禁用 SPC 以隔离测试
        };
        return new CycleProcessor(analyzer, evaluator, spcEngine, Options.Create(config),
            Mock.Of<ILogger<CycleProcessor>>());
    }

    /// <summary>构建一个合格品周期的 JSON 消息（所有参数在标称范围内）</summary>
    private static string BuildGoodCycleJson()
    {
        return JsonSerializer.Serialize(new
        {
            CycleId = 12345L,
            CycleNumber = 1,
            CycleTimeSeconds = 28.5,
            MoldId = "MOLD-A",
            InjectionPressureBar = 800.0,
            InjectionSpeedMmS = 120.0,
            PackingPressureBar = 600.0,
            PackingTimeS = 5.0,
            CoolingTimeS = 15.0,
            CushionMm = 8.0,
            NozzleTempDegC = 220.0,
            MoldTempFixedDegC = 60.0,
            MoldTempMovingDegC = 55.0,
            ShotWeightG = 45.0,
            CavityFeatures = new[]
            {
                new
                {
                    CavityNumber = 1,
                    PeakPressureBar = 350.0,
                    TimeToPeakMs = 200.0,
                    AreaUnderCurveBarMs = 50000.0,
                    FillTimeMs = 150.0,
                    GateFreezingTimeMs = 800.0
                }
            }
        });
    }

    [Fact]
    public void 正常周期应返回Good判定和Bin1分拣()
    {
        var processor = CreateProcessor();
        var (decision, command) = processor.ProcessCycleMessage("IMM-001", BuildGoodCycleJson());

        decision.Result.Should().Be(QualityResult.Good);
        decision.ConfidenceScore.Should().BeGreaterThan(0.9);
        decision.Violations.Should().BeEmpty();
        command.BinTarget.Should().Be(SortingBin.Good);
        command.RequiresImmediateStop.Should().BeFalse();
    }

    [Fact]
    public void 传感器故障应返回Scrap并要求停机()
    {
        // 型腔峰值压力极低（<10 Bar）但注射压力正常（>100 Bar）→ 传感器断线
        var json = JsonSerializer.Serialize(new
        {
            CycleId = 99999L,
            CycleNumber = 10,
            CycleTimeSeconds = 28.5,
            InjectionPressureBar = 800.0,
            CavityFeatures = new[]
            {
                new
                {
                    CavityNumber = 1,
                    PeakPressureBar = 0.5,  // 传感器故障：压力几乎为零
                    TimeToPeakMs = 0.0,
                    AreaUnderCurveBarMs = 10.0,
                    FillTimeMs = 0.0,
                    GateFreezingTimeMs = 0.0
                }
            }
        });

        var processor = CreateProcessor();
        var (decision, command) = processor.ProcessCycleMessage("IMM-001", json);

        decision.Result.Should().Be(QualityResult.Scrap);
        decision.Violations.Should().Contain(v => v.ViolationType == ViolationType.SensorFault);
        command.BinTarget.Should().Be(SortingBin.Scrap);
        command.RequiresImmediateStop.Should().BeTrue();
    }

    [Fact]
    public void 无效JSON应降级为Suspect而非抛出异常()
    {
        // Fail-Safe 设计：即使 JSON 解析失败，也不崩溃，返回可疑判定
        var processor = CreateProcessor();
        var (decision, command) = processor.ProcessCycleMessage("IMM-001", "{invalid json!!! }}}");

        decision.Result.Should().Be(QualityResult.Suspect);
        decision.Notes.Should().Contain("Processing error");
        command.BinTarget.Should().Be(SortingBin.Suspect);
    }

    [Fact]
    public void 配置更新后应使用新配置()
    {
        var processor = CreateProcessor();

        // 更新配置：添加一个严格的注射压力上限
        var config = new MoldingPara.Domain.Entities.ProcessMonitoringConfig
        {
            MachineId = "IMM-001",
            ConfigName = "Strict",
            ParameterLimits = new List<MoldingPara.Domain.Entities.SPC.MonitoringLimits>
            {
                new()
                {
                    ParameterName = "InjectionPressure",
                    Unit = "Bar",
                    LowerSpecLimit = 700,
                    LowerWarnLimit = 750,
                    UpperWarnLimit = 850,
                    UpperSpecLimit = 900,
                    IsActive = true
                }
            }
        };
        processor.UpdateMonitoringConfig("IMM-001", config);

        // 使用正常参数值（800 Bar 在 750-850 范围内）
        var (decision, _) = processor.ProcessCycleMessage("IMM-001", BuildGoodCycleJson());
        decision.Result.Should().Be(QualityResult.Good);
    }
}
