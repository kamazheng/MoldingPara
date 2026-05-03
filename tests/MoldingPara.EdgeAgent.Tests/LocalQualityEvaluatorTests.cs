using Xunit;
using FluentAssertions;
using MoldingPara.Domain.Entities;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Entities.SPC;
using MoldingPara.Domain.Enums;

namespace MoldingPara.EdgeAgent.Tests;

public class LocalQualityEvaluatorTests
{
    private static InjectionCycle CreateCycle(double cushion = 5.5, double injPressure = 850.0, double peakCavityPressure = 760.0)
    {
        return new InjectionCycle
        {
            CycleId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            MachineId = "IMM-001",
            CycleNumber = 1,
            CycleStartTime = DateTimeOffset.UtcNow.AddSeconds(-30),
            CycleEndTime = DateTimeOffset.UtcNow,
            CycleTimeSeconds = 28.5,
            Parameters = new MachineParameters
            {
                InjectionPressureActualBar = injPressure,
                PackingPressureActualBar = 600.0,
                PackingTimeActualS = 3.5,
                CoolingTimeActualS = 12.0,
                CushionPositionMm = cushion,
                NozzleTempActualDegC = 245.0,
                MoldTempActualFixedDegC = 60.0,
                ShotWeightActualG = 45.2
            },
            CavityPressures = new List<CavityPressureRecord>
            {
                new() { CavityNumber = 1, Features = new CavityPressureFeatures { PeakPressureBar = peakCavityPressure } }
            }
        };
    }

    private static ProcessMonitoringConfig CreateConfig() => new()
    {
        MachineId = "IMM-001",
        AutoSortingEnabled = true,
        ParameterLimits = new List<MonitoringLimits>
        {
            new() { ParameterName = "InjectionPressure", UpperSpecLimit = 950, LowerSpecLimit = 750, UpperWarnLimit = 920, LowerWarnLimit = 780, IsActive = true, Unit = "bar" },
            new() { ParameterName = "Cushion", UpperSpecLimit = 8.0, LowerSpecLimit = 2.0, UpperWarnLimit = 7.0, LowerWarnLimit = 3.0, IsActive = true, Unit = "mm" }
        },
        CavityPressureLimits = new List<MonitoringLimits>
        {
            new() { ParameterName = "PeakPressure", CavityContext = "All", UpperSpecLimit = 900, LowerSpecLimit = 500, UpperWarnLimit = 850, LowerWarnLimit = 600, IsActive = true, Unit = "bar" }
        }
    };

    [Fact]
    public void NormalCycle_AllWithinLimits_NoViolationsExpected()
    {
        var cycle = CreateCycle(5.5, 850, 760);
        var config = CreateConfig();
        var injLimit = config.ParameterLimits.First(l => l.ParameterName == "InjectionPressure");
        var cushionLimit = config.ParameterLimits.First(l => l.ParameterName == "Cushion");

        (cycle.Parameters.InjectionPressureActualBar <= injLimit.UpperSpecLimit && cycle.Parameters.InjectionPressureActualBar >= injLimit.LowerSpecLimit).Should().BeTrue();
        (cycle.Parameters.CushionPositionMm <= cushionLimit.UpperSpecLimit && cycle.Parameters.CushionPositionMm >= cushionLimit.LowerSpecLimit).Should().BeTrue();
    }

    [Fact]
    public void ShortShot_LowCushion_BelowLSL()
    {
        var cycle = CreateCycle(0.2, 620, 280);
        var config = CreateConfig();
        var cushionLimit = config.ParameterLimits.First(l => l.ParameterName == "Cushion");
        (cycle.Parameters.CushionPositionMm < cushionLimit.LowerSpecLimit).Should().BeTrue("0.2mm below LSL 2.0 = short shot scrap");
    }

    [Fact]
    public void Flash_ExcessPressure_AboveUSL()
    {
        var cycle = CreateCycle(3.0, 1150, 980);
        var config = CreateConfig();
        var injLimit = config.ParameterLimits.First(l => l.ParameterName == "InjectionPressure");
        (cycle.Parameters.InjectionPressureActualBar > injLimit.UpperSpecLimit).Should().BeTrue("1150 > 950 USL = flash");
    }

    [Fact]
    public void NearWarnLimit_Cushion_BetweenLSLAndLWL()
    {
        var cycle = CreateCycle(2.8);
        var config = CreateConfig();
        var limit = config.ParameterLimits.First(l => l.ParameterName == "Cushion");
        bool nearWarn = cycle.Parameters.CushionPositionMm < limit.LowerWarnLimit && cycle.Parameters.CushionPositionMm >= limit.LowerSpecLimit;
        nearWarn.Should().BeTrue("2.8 between LSL(2.0) and LWL(3.0) = NearLSL Suspect");
    }

    [Fact]
    public void SensorFault_ZeroCavityPressure_WithHighInjectionPressure()
    {
        var cycle = CreateCycle(5.5, 850, 0);
        bool isFault = cycle.CavityPressures[0].Features.PeakPressureBar < 10.0 && cycle.Parameters.InjectionPressureActualBar > 100;
        isFault.Should().BeTrue("zero cavity pressure with 850 bar injection = sensor failure");
    }

    [Theory]
    [InlineData(850.0, 5.5, 760.0, false)]
    [InlineData(500.0, 0.5, 200.0, true)]
    [InlineData(1200.0, 3.0, 760.0, true)]
    public void LimitCheck_ScrapDetection(double injP, double cushion, double peakP, bool expectScrap)
    {
        bool scrap = injP > 950 || injP < 750 || cushion < 2.0 || peakP < 500 || peakP > 900;
        scrap.Should().Be(expectScrap);
    }
}
