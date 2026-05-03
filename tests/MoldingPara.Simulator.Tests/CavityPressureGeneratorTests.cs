using FluentAssertions;
using MoldingPara.Simulator.Simulation;

namespace MoldingPara.Simulator.Tests;

/// <summary>
/// 型腔压力曲线生成器测试：验证模拟生成的压力曲线是否符合真实注塑机特征。
/// 包括峰值压力、阶段特征、传感器故障模拟等场景。
/// </summary>
public class CavityPressureGeneratorTests
{
    private readonly CavityPressureGenerator _generator = new(seed: 42);

    private static CavityPressureProfile CreateDefaultProfile() => new()
    {
        PeakPressureBar = 800f,
        PackingPressureBar = 580f,
        FillTimeS = 0.8f,
        PackingTimeS = 3.5f,
        CoolingTauS = 2.5f,
        TotalTimeMs = 28500f,  // 28.5秒完整周期
        SamplingRateHz = 1000f,
        CavityBalanceFactors = new[] { 1.0f, 0.98f, 0.96f, 0.94f }
    };

    private static FaultState NoFault() => new() { Scenario = "None", IsActive = false };

    /// <summary>验证生成的曲线样本数与采样率×总时间一致</summary>
    [Fact]
    public void Generate_ProducesCorrectSampleCount()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        int expected = (int)(profile.TotalTimeMs * profile.SamplingRateHz / 1000f);
        curve.PressureBar.Length.Should().Be(expected);
        curve.TimestampsMs.Length.Should().Be(expected);
    }

    /// <summary>验证峰值压力在合理范围内（应接近设定峰值 × 型腔平衡因子）</summary>
    [Fact]
    public void Generate_PeakPressureWithinExpectedRange()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        // 峰值应在设定值的±20%范围内（含噪声）
        curve.PeakPressureBar.Should().BeGreaterThan(profile.PeakPressureBar * 0.8f);
        curve.PeakPressureBar.Should().BeLessThan(profile.PeakPressureBar * 1.2f);
    }

    /// <summary>验证曲线以0压力开始（合模阶段无型腔压力）</summary>
    [Fact]
    public void Generate_StartsWithZeroPressure()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        // 前几个采样点应为0（合模阶段）
        curve.PressureBar[0].Should().Be(0f);
        curve.PressureBar[10].Should().Be(0f);
    }

    /// <summary>验证曲线以0压力结束（开模/待机阶段）</summary>
    [Fact]
    public void Generate_EndsWithNearZeroPressure()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        // 最后几个采样点应接近0
        int lastIdx = curve.PressureBar.Length - 1;
        curve.PressureBar[lastIdx].Should().BeLessThan(5f);
    }

    /// <summary>验证所有压力值非负（物理约束）</summary>
    [Fact]
    public void Generate_AllPressuresNonNegative()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        curve.PressureBar.Should().OnlyContain(p => p >= 0f, "压力不能为负值");
    }

    /// <summary>验证时间戳单调递增</summary>
    [Fact]
    public void Generate_TimestampsAreMonotonicallyIncreasing()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        for (int i = 1; i < curve.TimestampsMs.Length; i++)
        {
            curve.TimestampsMs[i].Should().BeGreaterThan(curve.TimestampsMs[i - 1]);
        }
    }

    /// <summary>验证填充时间为正值</summary>
    [Fact]
    public void Generate_FillTimeIsPositive()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        curve.FillTimeMs.Should().BeGreaterThan(0f);
    }

    /// <summary>验证曲线下面积（AUC）为正值</summary>
    [Fact]
    public void Generate_AreaUnderCurveIsPositive()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        curve.AreaUnderCurveBarMs.Should().BeGreaterThan(0f);
    }

    /// <summary>验证型腔平衡因子：1号型腔压力 > 4号型腔</summary>
    [Fact]
    public void Generate_CavityBalanceAffectsPeakPressure()
    {
        var profile = CreateDefaultProfile();
        var gen = new CavityPressureGenerator(seed: 100);

        var curve1 = gen.Generate(profile, 1, NoFault());
        gen = new CavityPressureGenerator(seed: 100);
        var curve4 = gen.Generate(profile, 4, NoFault());

        // 1号型腔平衡因子=1.0，4号=0.94，所以1号峰值应更高
        curve1.PeakPressureBar.Should().BeGreaterThan(curve4.PeakPressureBar);
    }

    /// <summary>验证ShortShot故障降低峰值压力</summary>
    [Fact]
    public void Generate_ShortShotFaultReducesPeakPressure()
    {
        var profile = CreateDefaultProfile();
        var gen1 = new CavityPressureGenerator(seed: 42);
        var normal = gen1.Generate(profile, 1, NoFault());

        var gen2 = new CavityPressureGenerator(seed: 42);
        var fault = new FaultState
        {
            Scenario = "ShortShot",
            IsActive = true,
            PressureMultiplier = 0.60f,
            FillTimeMultiplier = 1.5f,
            PeakPressureOverridePct = 35f
        };
        var shorted = gen2.Generate(profile, 1, fault);

        shorted.PeakPressureBar.Should().BeLessThan(normal.PeakPressureBar * 0.5f,
            "短射故障峰值应低于正常值的50%");
    }

    /// <summary>验证Flash故障增加峰值压力</summary>
    [Fact]
    public void Generate_FlashFaultIncreasesPeakPressure()
    {
        var profile = CreateDefaultProfile();
        var gen1 = new CavityPressureGenerator(seed: 42);
        var normal = gen1.Generate(profile, 1, NoFault());

        var gen2 = new CavityPressureGenerator(seed: 42);
        var fault = new FaultState
        {
            Scenario = "Flash",
            IsActive = true,
            PressureMultiplier = 1.35f,
            FillTimeMultiplier = 0.75f
        };
        var flashed = gen2.Generate(profile, 1, fault);

        flashed.PeakPressureBar.Should().BeGreaterThan(normal.PeakPressureBar,
            "飞边故障峰值应高于正常值");
    }

    /// <summary>验证传感器故障生成全0曲线</summary>
    [Fact]
    public void Generate_SensorDropoutProducesZeroCurve()
    {
        var profile = CreateDefaultProfile();
        var fault = new FaultState { Scenario = "SensorFailure", IsActive = true, SensorDropout = true };

        var curve = _generator.Generate(profile, 1, fault);

        curve.PeakPressureBar.Should().Be(0f);
        curve.PressureBar.Should().OnlyContain(p => p == 0f, "传感器故障应输出全0压力");
    }

    /// <summary>验证顶出阶段有短暂压力脉冲</summary>
    [Fact]
    public void Generate_EjectionPulseExists()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        // 查找顶出阶段的时间范围
        var phases = InjectionCyclePhases.BuildPhases(
            profile.TotalTimeMs / 1000.0, profile.FillTimeS,
            profile.PackingTimeS, profile.CoolingTauS);
        var ejectPhase = phases.FirstOrDefault(p => p.Name == "Eject");
        ejectPhase.Should().NotBeNull();

        // 顶出阶段应有非0压力（顶出器脉冲约15 Bar）
        int ejectStartIdx = (int)(ejectPhase!.StartMs * profile.SamplingRateHz / 1000f);
        int ejectEndIdx = (int)(ejectPhase.EndMs * profile.SamplingRateHz / 1000f);
        ejectEndIdx = Math.Min(ejectEndIdx, curve.PressureBar.Length - 1);

        var ejectPressures = curve.PressureBar[ejectStartIdx..ejectEndIdx];
        ejectPressures.Max().Should().BeGreaterThan(3f, "顶出阶段应有压力脉冲");
    }

    /// <summary>验证填充阶段AUC为正值</summary>
    [Fact]
    public void Generate_FillPhaseAucIsPositive()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        curve.FillPhaseAucBarMs.Should().BeGreaterThan(0f, "填充阶段积分应为正值");
    }

    /// <summary>验证保压阶段AUC为正值</summary>
    [Fact]
    public void Generate_PackingPhaseAucIsPositive()
    {
        var profile = CreateDefaultProfile();
        var curve = _generator.Generate(profile, 1, NoFault());

        curve.PackingPhaseAucBarMs.Should().BeGreaterThan(0f, "保压阶段积分应为正值");
    }
}
