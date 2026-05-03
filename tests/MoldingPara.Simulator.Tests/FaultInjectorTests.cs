using FluentAssertions;
using MoldingPara.Simulator.Configuration;
using MoldingPara.Simulator.Simulation;

namespace MoldingPara.Simulator.Tests;

/// <summary>
/// 故障注入器测试：验证按计划注入的故障场景（短射、飞边、缩痕等）是否正确触发。
/// </summary>
public class FaultInjectorTests
{
    /// <summary>验证无故障计划时返回无故障状态</summary>
    [Fact]
    public void GetFaultState_NoSchedule_ReturnsNoFault()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>());

        var state = injector.GetFaultStateForShot(1);

        state.IsActive.Should().BeFalse();
        state.Scenario.Should().Be("None");
    }

    /// <summary>验证在故障范围内的射次触发故障</summary>
    [Fact]
    public void GetFaultState_WithinFaultRange_ReturnsFault()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "ShortShot", StartShot = 10, DurationShots = 5, Probability = 1.0 }
        });

        var state = injector.GetFaultStateForShot(12);

        state.IsActive.Should().BeTrue();
        state.Scenario.Should().Be("ShortShot");
    }

    /// <summary>验证在故障范围外的射次不触发故障</summary>
    [Fact]
    public void GetFaultState_OutsideFaultRange_ReturnsNoFault()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "Flash", StartShot = 50, DurationShots = 3, Probability = 1.0 }
        });

        var state = injector.GetFaultStateForShot(20);

        state.IsActive.Should().BeFalse();
    }

    /// <summary>验证ShortShot故障参数正确（低压力、慢填充）</summary>
    [Fact]
    public void GetFaultState_ShortShot_HasCorrectParameters()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "ShortShot", StartShot = 1, DurationShots = 10, Probability = 1.0 }
        });

        var state = injector.GetFaultStateForShot(5);

        state.PressureMultiplier.Should().BeLessThan(1.0f, "短射应降低压力");
        state.FillTimeMultiplier.Should().BeGreaterThan(1.0f, "短射填充时间应增加");
        state.PeakPressureOverridePct.Should().BeGreaterThan(0f, "短射应覆盖峰值压力");
    }

    /// <summary>验证Flash故障参数正确（高压力、快填充）</summary>
    [Fact]
    public void GetFaultState_Flash_HasCorrectParameters()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "Flash", StartShot = 1, DurationShots = 10, Probability = 1.0 }
        });

        var state = injector.GetFaultStateForShot(5);

        state.PressureMultiplier.Should().BeGreaterThan(1.0f, "飞边应增加压力");
        state.FillTimeMultiplier.Should().BeLessThan(1.0f, "飞边填充时间应减少");
    }

    /// <summary>验证SensorFailure故障设置SensorDropout标志</summary>
    [Fact]
    public void GetFaultState_SensorFailure_SetsSensorDropout()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "SensorFailure", StartShot = 1, DurationShots = 10, Probability = 1.0 }
        });

        var state = injector.GetFaultStateForShot(5);

        state.SensorDropout.Should().BeTrue("传感器故障应设置 SensorDropout=true");
    }

    /// <summary>验证多个故障计划可以共存（按射次范围区分）</summary>
    [Fact]
    public void GetFaultState_MultipleFaults_CorrectlyScheduled()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "ShortShot", StartShot = 10, DurationShots = 5, Probability = 1.0 },
            new() { Scenario = "Flash", StartShot = 50, DurationShots = 3, Probability = 1.0 }
        });

        var state10 = injector.GetFaultStateForShot(12);
        var state50 = injector.GetFaultStateForShot(51);
        var state30 = injector.GetFaultStateForShot(30);

        state10.Scenario.Should().Be("ShortShot");
        state50.Scenario.Should().Be("Flash");
        state30.IsActive.Should().BeFalse();
    }

    /// <summary>验证概率为0时不触发故障</summary>
    [Fact]
    public void GetFaultState_ZeroProbability_NeverTriggers()
    {
        var injector = new FaultInjector(seed: 42);
        injector.LoadSchedule(new List<ScheduledFaultConfig>
        {
            new() { Scenario = "ShortShot", StartShot = 1, DurationShots = 100, Probability = 0.0 }
        });

        // 测试多个射次，全部应为无故障
        for (int i = 1; i <= 50; i++)
        {
            var state = injector.GetFaultStateForShot(i);
            state.IsActive.Should().BeFalse();
        }
    }
}
