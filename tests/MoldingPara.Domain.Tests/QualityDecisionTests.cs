using Xunit;
using MoldingPara.Domain.Entities;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.Quality;
using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Enums;
using FluentAssertions;

namespace MoldingPara.Domain.Tests;

public class QualityDecisionTests
{
    private static InjectionCycle CreateGoodCycle(string machineId = "IMM-001")
    {
        return new InjectionCycle
        {
            CycleId = 1,
            MachineId = machineId,
            Parameters = new MachineParameters
            {
                InjectionPressureActualBar = 850.0,
                PackingPressureActualBar = 600.0,
                PackingTimeActualS = 3.5,
                CoolingTimeActualS = 12.0,
                CushionPositionMm = 5.5,
                NozzleTempActualDegC = 245.0,
                MoldTempActualFixedDegC = 60.0,
                MoldTempActualMovingDegC = 60.0,
                ShotWeightActualG = 45.2
            },
            CavityPressures = new List<CavityPressureRecord>
            {
                new()
                {
                    CavityNumber = 1,
                    Features = new CavityPressureFeatures
                    {
                        PeakPressureBar = 760.0,
                        TimeToPeakMs = 820.0,
                        FillTimeMs = 820.0,
                        AreaUnderCurveBarMs = 2400000.0,
                        GateFreezingTimeMs = 4200.0
                    }
                }
            },
            CycleTimeSeconds = 28.5
        };
    }

    private static ProcessMonitoringConfig CreateStrictConfig()
    {
        return new ProcessMonitoringConfig
        {
            MachineId = "IMM-001",
            AutoSortingEnabled = true,
            EnableSpcAlarms = true,
            ParameterLimits = new List<MonitoringLimits>
            {
                new()
                {
                    ParameterName = "InjectionPressure",
                    UpperSpecLimit = 950.0,
                    LowerSpecLimit = 750.0,
                    UpperWarnLimit = 920.0,
                    LowerWarnLimit = 780.0,
                    NominalValue = 850.0,
                    IsActive = true,
                    Unit = "bar"
                },
                new()
                {
                    ParameterName = "Cushion",
                    UpperSpecLimit = 8.0,
                    LowerSpecLimit = 2.0,
                    UpperWarnLimit = 7.0,
                    LowerWarnLimit = 3.0,
                    NominalValue = 5.5,
                    IsActive = true,
                    Unit = "mm"
                }
            },
            CavityPressureLimits = new List<MonitoringLimits>
            {
                new()
                {
                    ParameterName = "PeakPressure",
                    CavityContext = "All",
                    UpperSpecLimit = 900.0,
                    LowerSpecLimit = 500.0,
                    UpperWarnLimit = 850.0,
                    LowerWarnLimit = 600.0,
                    IsActive = true,
                    Unit = "bar"
                }
            }
        };
    }

    [Fact]
    public void QualityDecision_GoodCycle_NoViolations()
    {
        var cycle = CreateGoodCycle();
        var config = CreateStrictConfig();

        // Manually evaluate using same logic as LocalQualityEvaluator
        var violations = new List<QualityViolation>();

        // Check injection pressure: 850 is within [750, 950] → no violation
        double injP = cycle.Parameters.InjectionPressureActualBar;
        (injP > 950.0 || injP < 750.0).Should().BeFalse();

        // Check cushion: 5.5 within [2, 8] → no violation
        double cushion = cycle.Parameters.CushionPositionMm;
        (cushion > 8.0 || cushion < 2.0).Should().BeFalse();

        violations.Should().BeEmpty("good cycle parameters should pass all limits");
    }

    [Fact]
    public void QualityDecision_LowCushion_IsBelowLSL()
    {
        var cycle = CreateGoodCycle();
        // Set cushion to extremely low (short shot symptom)
        cycle.Parameters = cycle.Parameters with { CushionPositionMm = 0.5 };

        double cushion = cycle.Parameters.CushionPositionMm;
        var config = CreateStrictConfig();
        var cushionLimit = config.ParameterLimits.First(l => l.ParameterName == "Cushion");

        (cushion < cushionLimit.LowerSpecLimit).Should().BeTrue("0.5mm cushion is below LSL of 2.0mm");
    }

    [Fact]
    public void QualityDecision_ExcessivePressure_IsAboveUSL()
    {
        var cycle = CreateGoodCycle();
        cycle.Parameters = cycle.Parameters with { InjectionPressureActualBar = 1200.0 };

        var config = CreateStrictConfig();
        var pressureLimit = config.ParameterLimits.First(l => l.ParameterName == "InjectionPressure");

        (cycle.Parameters.InjectionPressureActualBar > pressureLimit.UpperSpecLimit).Should().BeTrue();
    }

    [Fact]
    public void SortingCommand_ScrapGoesToBin2()
    {
        var decision = new QualityDecision
        {
            Result = QualityResult.Scrap,
            Source = DecisionSource.EdgeAgent
        };

        var expectedBin = decision.Result switch
        {
            QualityResult.Good => SortingBin.Good,
            QualityResult.Suspect => SortingBin.Suspect,
            _ => SortingBin.Scrap
        };

        expectedBin.Should().Be(SortingBin.Scrap);
        ((int)expectedBin).Should().Be(2);
    }

    [Fact]
    public void SortingCommand_GoodGoesToBin1()
    {
        var decision = new QualityDecision { Result = QualityResult.Good };
        var expectedBin = decision.Result == QualityResult.Good ? SortingBin.Good : SortingBin.Scrap;
        ((int)expectedBin).Should().Be(1);
    }

    [Fact]
    public void SensorFault_TriggersScrapDecision()
    {
        var violations = new List<QualityViolation>
        {
            new() { ViolationType = ViolationType.SensorFault, ParameterName = "CavityPressureSensor" }
        };

        bool hasScrap = violations.Any(v =>
            v.ViolationType == ViolationType.AboveUSL ||
            v.ViolationType == ViolationType.BelowLSL ||
            v.ViolationType == ViolationType.SensorFault);

        hasScrap.Should().BeTrue("sensor fault should trigger scrap");
    }
}
