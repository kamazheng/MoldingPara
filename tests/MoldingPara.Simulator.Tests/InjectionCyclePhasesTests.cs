using FluentAssertions;
using MoldingPara.Simulator.Simulation;

namespace MoldingPara.Simulator.Tests;

/// <summary>
/// 注塑周期阶段时间线测试：验证 InjectionCyclePhases.BuildPhases 生成的阶段划分是否正确。
/// 阶段顺序：合模 → 注射 → 保压 → 冷却 → 开模 → 顶出 → 待机
/// </summary>
public class InjectionCyclePhasesTests
{
    /// <summary>验证阶段数量和名称顺序</summary>
    [Fact]
    public void BuildPhases_ReturnsCorrectPhaseNames()
    {
        var phases = InjectionCyclePhases.BuildPhases(28.5, 0.8f, 3.5f, 2.5f);

        phases.Should().HaveCountGreaterThanOrEqualTo(6);
        phases[0].Name.Should().Be("MoldClose");
        phases[1].Name.Should().Be("Inject");
        phases[2].Name.Should().Be("Pack");
        phases[3].Name.Should().Be("Cool");
        phases[4].Name.Should().Be("MoldOpen");
        phases[5].Name.Should().Be("Eject");
    }

    /// <summary>验证包含Idle阶段（当有剩余时间时）</summary>
    [Fact]
    public void BuildPhases_IncludesIdlePhaseWhenTimeRemains()
    {
        var phases = InjectionCyclePhases.BuildPhases(28.5, 0.8f, 3.5f, 2.5f);

        phases.Should().Contain(p => p.Name == "Idle");
    }

    /// <summary>验证所有阶段连续无间隔（EndMs == 下一阶段StartMs）</summary>
    [Fact]
    public void BuildPhases_PhasesAreContiguous()
    {
        var phases = InjectionCyclePhases.BuildPhases(28.5, 0.8f, 3.5f, 2.5f);

        for (int i = 1; i < phases.Count; i++)
        {
            phases[i].StartMs.Should().BeApproximately(phases[i - 1].EndMs, 0.01f,
                $"阶段 {phases[i].Name} 应紧接在 {phases[i - 1].Name} 之后");
        }
    }

    /// <summary>验证最后一个阶段的EndMs等于总周期时间</summary>
    [Fact]
    public void BuildPhases_LastPhaseEndsAtTotalCycleTime()
    {
        double cycleTimeS = 28.5;
        var phases = InjectionCyclePhases.BuildPhases(cycleTimeS, 0.8f, 3.5f, 2.5f);

        float totalMs = (float)(cycleTimeS * 1000);
        phases.Last().EndMs.Should().BeApproximately(totalMs, 1f);
    }

    /// <summary>验证注射阶段时长与填充时间参数一致</summary>
    [Fact]
    public void BuildPhases_InjectPhaseDurationMatchesFillTime()
    {
        float fillTimeS = 0.8f;
        var phases = InjectionCyclePhases.BuildPhases(28.5, fillTimeS, 3.5f, 2.5f);

        var inject = phases.First(p => p.Name == "Inject");
        inject.DurationMs.Should().BeApproximately(fillTimeS * 1000f, 0.01f);
    }

    /// <summary>验证保压阶段时长与保压时间参数一致</summary>
    [Fact]
    public void BuildPhases_PackPhaseDurationMatchesPackingTime()
    {
        float packingTimeS = 3.5f;
        var phases = InjectionCyclePhases.BuildPhases(28.5, 0.8f, packingTimeS, 2.5f);

        var pack = phases.First(p => p.Name == "Pack");
        pack.DurationMs.Should().BeApproximately(packingTimeS * 1000f, 0.01f);
    }

    /// <summary>验证每个阶段的持续时间均为正数</summary>
    [Fact]
    public void BuildPhases_AllPhasesHavePositiveDuration()
    {
        var phases = InjectionCyclePhases.BuildPhases(28.5, 0.8f, 3.5f, 2.5f);

        foreach (var phase in phases)
        {
            phase.DurationMs.Should().BeGreaterThan(0, $"阶段 {phase.Name} 持续时间应为正数");
        }
    }

    /// <summary>验证短周期时间也能正确生成阶段</summary>
    [Fact]
    public void BuildPhases_WorksWithShortCycleTime()
    {
        var phases = InjectionCyclePhases.BuildPhases(10.0, 0.5f, 2.0f, 1.5f);

        phases.Should().HaveCountGreaterThanOrEqualTo(6);
        phases[0].StartMs.Should().Be(0f);
    }

    /// <summary>验证不同周期时间下阶段比例一致</summary>
    [Fact]
    public void BuildPhases_MoldCloseRatioIsConsistent()
    {
        var phases1 = InjectionCyclePhases.BuildPhases(20.0, 0.8f, 3.5f, 2.5f);
        var phases2 = InjectionCyclePhases.BuildPhases(40.0, 0.8f, 3.5f, 2.5f);

        float ratio1 = phases1[0].DurationMs / (20000f);
        float ratio2 = phases2[0].DurationMs / (40000f);

        ratio1.Should().BeApproximately(ratio2, 0.001f, "合模阶段占总时间的比例应一致");
    }
}
