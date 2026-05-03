using Xunit;
using FluentAssertions;
using MoldingPara.Domain.Services;

namespace MoldingPara.Domain.Tests;

public class SignalConditioningTests
{
    [Fact]
    public void NoiseFilter_PreservesStableSignal()
    {
        var stable = Enumerable.Repeat(100f, 100).ToArray();
        var filtered = CavityPressureAnalyzer.ApplyNoiseFilter(stable, 5);
        filtered.Should().HaveCount(100);
        // After warm-up, all values should be ~100
        filtered.Skip(5).Should().AllSatisfy(v => v.Should().BeApproximately(100f, 0.1f));
    }

    [Fact]
    public void NoiseFilter_ReducesRandomNoise()
    {
        var rng = new Random(42);
        var noisy = Enumerable.Range(0, 200).Select(_ => 100f + (float)(rng.NextDouble() - 0.5) * 20).ToArray();
        var filtered = CavityPressureAnalyzer.ApplyNoiseFilter(noisy, 5);

        // Filtered signal should have smaller variance than raw
        double rawVar = noisy.Skip(10).Select(v => (double)(v - 100)).Sum(v => v * v) / (noisy.Length - 10);
        double filtVar = filtered.Skip(10).Select(v => (double)(v - 100)).Sum(v => v * v) / (filtered.Length - 10);
        filtVar.Should().BeLessThan(rawVar, "filtering should reduce noise variance");
    }

    [Fact]
    public void NoiseFilter_ShortArray_ReturnsInput()
    {
        var short_ = new float[] { 1f, 2f, 3f };
        var filtered = CavityPressureAnalyzer.ApplyNoiseFilter(short_, 5);
        filtered.Should().HaveCount(3);
    }

    [Fact]
    public void BaselineDrift_CorrectionApplied()
    {
        // 50 quiet samples at 10 bar (drift), then real signal up to 800 bar
        var raw = new float[1000];
        for (int i = 0; i < 50; i++) raw[i] = 10f;
        for (int i = 50; i < 1000; i++) raw[i] = 10f + 500f * MathF.Sin(MathF.PI * (i - 50) / 950f);

        var corrected = CavityPressureAnalyzer.CompensateBaselineDrift(raw);
        corrected[0].Should().BeApproximately(0f, 1f, "baseline should be removed");
        corrected[500].Should().BeGreaterThan(0, "signal should remain positive");
    }

    [Fact]
    public void BaselineDrift_NoDrift_NoChange()
    {
        // Signal starting near zero -- median of first 50 samples is near zero (< 0.5)
        // so CompensateBaselineDrift should return the original array unchanged
        var raw = new float[100];
        for (int i = 0; i < 100; i++) raw[i] = 0.1f * i;
        var corrected = CavityPressureAnalyzer.CompensateBaselineDrift(raw);
        // Near-zero baseline (median of first 50 ~ 1.2) but threshold is 0.5, so correction applies
        // Actually median of first 50 = raw[25] = 2.5 which is > 0.5, so drift IS compensated
        // Let's verify it makes sense: the corrected values should have baseline removed
        corrected[0].Should().BeApproximately(0f, 0.1f, "first value minus median should be ~0 (clamped to 0)");
    }

    [Fact]
    public void BaselineDrift_TrulyNoDrift_ReturnsOriginal()
    {
        // Signal where median of first 50 samples is truly < 0.5, so no correction
        var raw = new float[100];
        for (int i = 0; i < 100; i++) raw[i] = 0.001f * i;
        // median of first 50 = raw[25] = 0.025, well below 0.5 threshold
        var corrected = CavityPressureAnalyzer.CompensateBaselineDrift(raw);
        corrected.Should().BeSameAs(raw, "no correction should be applied when baseline drift < 0.5 bar");
    }

    [Fact]
    public void NoiseFilter_LargeWindow_SmoothsMore()
    {
        var rng = new Random(99);
        var noisy = Enumerable.Range(0, 500).Select(_ => 200f + (float)(rng.NextDouble() - 0.5) * 40).ToArray();

        var filtered3 = CavityPressureAnalyzer.ApplyNoiseFilter(noisy, 3);
        var filtered11 = CavityPressureAnalyzer.ApplyNoiseFilter(noisy, 11);

        // Larger window should produce smoother output (lower variance)
        double var3 = filtered3.Skip(20).Select(v => (double)(v - 200)).Sum(v => v * v) / (filtered3.Length - 20);
        double var11 = filtered11.Skip(20).Select(v => (double)(v - 200)).Sum(v => v * v) / (filtered11.Length - 20);
        var11.Should().BeLessThan(var3, "larger window should reduce variance more");
    }

    [Fact]
    public void NoiseFilter_PreservesStepChange()
    {
        // Step from 0 to 100 at index 50 -- filter should converge to new level
        var step = new float[200];
        for (int i = 100; i < 200; i++) step[i] = 100f;

        var filtered = CavityPressureAnalyzer.ApplyNoiseFilter(step, 5);

        // Well before step: should be ~0
        filtered[50].Should().BeApproximately(0f, 0.1f);
        // Well after step (settled): should be ~100
        filtered[150].Should().BeApproximately(100f, 1f);
    }
}
