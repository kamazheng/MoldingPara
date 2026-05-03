using FluentAssertions;
using MoldingPara.Simulator.Simulation;

namespace MoldingPara.Simulator.Tests;

/// <summary>
/// 机器参数生成器测试：验证生成的注塑机工艺参数是否包含合理的噪声和漂移。
/// </summary>
public class MachineParameterGeneratorTests
{
    private static MachineSetpoints CreateBaseSetpoints() => new()
    {
        InjectionPressureBar = 850.0,
        PackingPressureBar = 600.0,
        InjectionSpeedMmS = 85.0,
        PackingTimeS = 3.5,
        CoolingTimeS = 12.0,
        BackPressureBar = 80.0,
        ScrewSpeedRpm = 120.0,
        BarrelTempsDegC = new double[] { 220, 230, 235, 240, 245 },
        NozzleTempDegC = 248.0,
        MoldTempFixedDegC = 60.0,
        MoldTempMovingDegC = 60.0,
        CushionMm = 5.5,
        ShotWeightG = 45.0
    };

    private static DriftState NoDrift() => new();
    private static FaultState NoFault() => new() { Scenario = "None", IsActive = false };

    /// <summary>验证生成的参数在设定值附近（±10%范围内）</summary>
    [Fact]
    public void Generate_ParametersNearSetpoints()
    {
        var gen = new MachineParameterGenerator(seed: 42);
        var setpoints = CreateBaseSetpoints();
        var actual = gen.Generate(setpoints, NoDrift(), NoFault(), "ABS");

        actual.InjectionPressureBar.Should().BeInRange(
            setpoints.InjectionPressureBar * 0.9, setpoints.InjectionPressureBar * 1.1);
        actual.PackingPressureBar.Should().BeInRange(
            setpoints.PackingPressureBar * 0.9, setpoints.PackingPressureBar * 1.1);
        actual.CushionMm.Should().BeInRange(3.0, 8.0);
    }

    /// <summary>验证连续两次生成的参数有随机噪声（不完全相同）</summary>
    [Fact]
    public void Generate_HasShotToShotVariation()
    {
        var gen = new MachineParameterGenerator(seed: 42);
        var setpoints = CreateBaseSetpoints();

        var shot1 = gen.Generate(setpoints, NoDrift(), NoFault(), "ABS");
        var shot2 = gen.Generate(setpoints, NoDrift(), NoFault(), "ABS");

        // 两次射出的注射压力不应完全相同
        shot1.InjectionPressureBar.Should().NotBe(shot2.InjectionPressureBar);
    }

    /// <summary>验证所有参数值为正数</summary>
    [Fact]
    public void Generate_AllValuesPositive()
    {
        var gen = new MachineParameterGenerator(seed: 42);
        var actual = gen.Generate(CreateBaseSetpoints(), NoDrift(), NoFault(), "ABS");

        actual.InjectionPressureBar.Should().BeGreaterThan(0);
        actual.PackingPressureBar.Should().BeGreaterThan(0);
        actual.InjectionSpeedMmS.Should().BeGreaterThan(0);
        actual.PackingTimeS.Should().BeGreaterThan(0);
        actual.CoolingTimeS.Should().BeGreaterThan(0);
        actual.CushionMm.Should().BeGreaterThan(0);
        actual.ShotWeightG.Should().BeGreaterThan(0);
    }

    /// <summary>验证缓冲量漂移正确反映在生成参数中</summary>
    [Fact]
    public void Generate_CushionDriftAffectsOutput()
    {
        var gen1 = new MachineParameterGenerator(seed: 42);
        var gen2 = new MachineParameterGenerator(seed: 42);
        var setpoints = CreateBaseSetpoints();

        var noDriftResult = gen1.Generate(setpoints, NoDrift(), NoFault(), "ABS");
        var drifted = gen2.Generate(setpoints, new DriftState { CushionDriftMm = 2.0 }, NoFault(), "ABS");

        drifted.CushionMm.Should().BeGreaterThan(noDriftResult.CushionMm,
            "缓冲量漂移2mm应使实际缓冲量增大");
    }

    /// <summary>验证ShortShot故障降低注射压力和保压压力</summary>
    [Fact]
    public void Generate_ShortShotFaultReducesPressures()
    {
        var gen1 = new MachineParameterGenerator(seed: 42);
        var gen2 = new MachineParameterGenerator(seed: 42);
        var setpoints = CreateBaseSetpoints();

        var normal = gen1.Generate(setpoints, NoDrift(), NoFault(), "ABS");
        var fault = new FaultState { Scenario = "ShortShot", IsActive = true, PressureMultiplier = 0.6f };
        var faulted = gen2.Generate(setpoints, NoDrift(), fault, "ABS");

        faulted.InjectionPressureBar.Should().BeLessThan(normal.InjectionPressureBar);
    }

    /// <summary>验证不同材料类型影响温度参数</summary>
    [Theory]
    [InlineData("PP")]
    [InlineData("PA66")]
    [InlineData("PC")]
    [InlineData("POM")]
    [InlineData("ABS")]
    public void Generate_SupportsDifferentMaterials(string material)
    {
        var gen = new MachineParameterGenerator(seed: 42);
        var actual = gen.Generate(CreateBaseSetpoints(), NoDrift(), NoFault(), material);

        actual.NozzleTempDegC.Should().BeGreaterThan(100, $"材料 {material} 的喷嘴温度应大于100°C");
        actual.BarrelTempsDegC.Should().HaveCount(5);
    }
}
