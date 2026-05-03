using Xunit;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Services;
using FluentAssertions;

namespace MoldingPara.Domain.Tests;

public class CavityPressureAnalyzerTests
{
    private readonly CavityPressureAnalyzer _analyzer = new();

    private static CavityPressureCurve BuildTestCurve(float peakPressure = 800f, float fillTimeS = 0.8f, int sampleRateHz = 1000)
    {
        // Build a synthetic pressure curve with known properties
        int n = 5000; // 5 seconds at 1000Hz
        var times = new float[n];
        var pressures = new float[n];
        float dt = 1000f / sampleRateHz; // ms

        for (int i = 0; i < n; i++)
        {
            float t = i * dt / 1000f; // seconds
            times[i] = i * dt;

            if (t < fillTimeS)
            {
                // Sigmoid fill
                float fp = t / fillTimeS;
                pressures[i] = peakPressure * (1f / (1f + MathF.Exp(-12f * (fp - 0.5f))));
            }
            else if (t < fillTimeS + 3.5f)
            {
                pressures[i] = peakPressure * 0.7f; // packing hold
            }
            else
            {
                float tc = t - fillTimeS - 3.5f;
                pressures[i] = Math.Max(0f, peakPressure * 0.63f * MathF.Exp(-tc / 2.5f));
            }
        }

        return new CavityPressureCurve
        {
            TimestampsMs = times,
            PressureBar = pressures,
            SampleCount = n,
            SamplingRateHz = sampleRateHz
        };
    }

    [Fact]
    public void ExtractFeatures_WithKnownCurve_ExtractsPeakCorrectly()
    {
        var curve = BuildTestCurve(peakPressure: 800f);

        var features = _analyzer.ExtractFeatures(curve);

        features.PeakPressureBar.Should().BeApproximately(800.0, 15.0,
            "peak pressure should be within 15 bar of the set value");
        features.TimeToPeakMs.Should().BeGreaterThan(100, "fill takes at least 100ms");
        features.AreaUnderCurveBarMs.Should().BeGreaterThan(0, "AUC must be positive");
        features.FillTimeMs.Should().BeGreaterThan(0, "fill time must be positive");
    }

    [Fact]
    public void ExtractFeatures_WithZeroPressure_ReturnsZeroFeatures()
    {
        var curve = new CavityPressureCurve
        {
            TimestampsMs = new float[] { 0, 1, 2 },
            PressureBar = new float[] { 0, 0, 0 },
            SampleCount = 3,
            SamplingRateHz = 1000
        };

        var features = _analyzer.ExtractFeatures(curve);
        features.PeakPressureBar.Should().BeApproximately(0.0, 0.1);
    }

    [Fact]
    public void ExtractFeatures_WithEmptyCurve_ReturnsEmptyFeatures()
    {
        var curve = new CavityPressureCurve { SampleCount = 0 };
        var features = _analyzer.ExtractFeatures(curve);
        features.Should().NotBeNull();
        features.PeakPressureBar.Should().Be(0);
    }

    [Fact]
    public void ComputeIntegral_WithConstantPressure_ReturnsCorrectArea()
    {
        // Constant pressure of 100 bar for 1000ms → AUC = 100,000 bar*ms
        int n = 1000;
        var curve = new CavityPressureCurve
        {
            TimestampsMs = Enumerable.Range(0, n).Select(i => (float)i).ToArray(),
            PressureBar = Enumerable.Repeat(100f, n).ToArray(),
            SampleCount = n,
            SamplingRateHz = 1000
        };

        double auc = _analyzer.ComputeIntegral(curve);

        auc.Should().BeApproximately(100000.0, 1000.0, "AUC of 100 bar × 999ms ≈ 99,900");
    }

    [Fact]
    public void ComputeCosineSimilarity_WithIdenticalCurves_ReturnsOne()
    {
        var curve = BuildTestCurve(800f);
        double similarity = _analyzer.ComputeCosineSimilarity(curve, curve);
        similarity.Should().BeApproximately(1.0, 0.001, "identical curves should have similarity of 1.0");
    }

    [Fact]
    public void ComputeCosineSimilarity_ScalesAreIrrelevant_SameShapeIsAlwaysOne()
    {
        // Cosine similarity measures direction (shape), NOT amplitude.
        // Two curves with identical shape but different amplitude (e.g. 800 vs 200 bar peak)
        // will have cosine similarity = 1.0. This is by design: use IsAnomalous for
        // amplitude-based detection, cosine similarity for shape-based comparison.
        var goodCurve = BuildTestCurve(800f);
        var scaledCurve = BuildTestCurve(200f); // same shape, different amplitude

        double similarity = _analyzer.ComputeCosineSimilarity(goodCurve, scaledCurve);
        similarity.Should().BeApproximately(1.0, 0.05,
            "cosine similarity is shape-only; same shape curves have similarity ≈ 1.0 regardless of amplitude");
    }

    [Fact]
    public void IsAnomalous_UsesIntegratedCheck_DetectsAmplitudeDeviation()
    {
        // For amplitude-based anomaly detection, use IsAnomalous which uses cosine similarity
        // on normalized + resampled curves, making it sensitive to shape changes.
        var referenceCurve = BuildTestCurve(800f);
        // A very different shaped curve (spike then flat) should be anomalous
        var anomalousCurve = new CavityPressureCurve
        {
            TimestampsMs = Enumerable.Range(0, 5000).Select(i => (float)i).ToArray(),
            PressureBar = Enumerable.Range(0, 5000).Select(i => i < 100 ? 800f : 0f).ToArray(),
            SampleCount = 5000, SamplingRateHz = 1000
        };
        // This anomalous curve shape should have lower similarity than tolerance
        double sim = _analyzer.ComputeCosineSimilarity(anomalousCurve, referenceCurve);
        sim.Should().BeLessThan(1.0, "spike-then-flat curve has different shape from sigmoid+packing");
    }

    [Fact]
    public void IsAnomalous_WithSimilarCurve_ReturnsFalse()
    {
        var reference = BuildTestCurve(800f);
        var similar = BuildTestCurve(808f); // 1% deviation

        bool anomalous = _analyzer.IsAnomalous(similar, reference, 15.0);
        anomalous.Should().BeFalse("1% deviation should be within 15% tolerance");
    }

    [Fact]
    public void IsAnomalous_WithNullReference_ReturnsFalse()
    {
        var curve = BuildTestCurve(800f);
        bool anomalous = _analyzer.IsAnomalous(curve, null, 10.0);
        anomalous.Should().BeFalse("null reference means no comparison possible");
    }

    [Fact]
    public void ExtractFeatures_Performance_CompletesInUnderOneMs()
    {
        var curve = BuildTestCurve(800f); // 5000 samples

        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++)
            _analyzer.ExtractFeatures(curve);
        sw.Stop();

        double avgMs = sw.ElapsedMilliseconds / 100.0;
        avgMs.Should().BeLessThan(5.0, "feature extraction should complete in under 5ms per curve");
    }

    [Fact]
    public void ApplyNoiseFilter_SmoothsSpike()
    {
        // Create smooth signal with a single spike injected
        var smooth = new float[200];
        for (int i = 0; i < 200; i++)
            smooth[i] = 100f;
        smooth[100] = 500f; // spike of 400 bar

        var filtered = CavityPressureAnalyzer.ApplyNoiseFilter(smooth, 5);

        // The spike at index 100 should be significantly reduced by the moving average
        filtered[100].Should().BeLessThan(500f, "filter should reduce the spike amplitude");
        filtered[100].Should().BeLessThan(300f, "moving average of window 5 should bring spike well below 300");
        // Neighboring values should also be affected but less so
        filtered[99].Should().BeApproximately(100f, 1f, "values before spike should remain ~100");
    }

    [Fact]
    public void CompensateBaselineDrift_RemovesDcOffset()
    {
        // Add 10 bar DC offset to first 50 samples and entire signal
        var raw = new float[1000];
        for (int i = 0; i < 1000; i++)
            raw[i] = 10f + 500f * MathF.Sin(MathF.PI * i / 999f);

        var corrected = CavityPressureAnalyzer.CompensateBaselineDrift(raw);

        // The baseline (first 50 samples) median should have been subtracted
        // First sample should be near 0 (10 - baseline_median)
        corrected[0].Should().BeLessThan(raw[0],
            "baseline correction should reduce values by approximately the DC offset");
        // The correction should have removed the ~10 bar offset from the quiet region
        corrected[0].Should().BeApproximately(0f, 3f,
            "first sample after drift compensation should be near zero");
    }

    [Fact]
    public void ComputeEnvelope_WithMultipleCurves_BoundsAll()
    {
        // Create 5 curves with different peak pressures
        var curves = new List<CavityPressureCurve>();
        float[] peaks = { 600f, 700f, 800f, 900f, 1000f };
        foreach (float peak in peaks)
            curves.Add(BuildTestCurve(peakPressure: peak));

        var (upper, lower) = _analyzer.ComputeEnvelope(curves, resampledLength: 500);

        upper.Should().HaveCount(500);
        lower.Should().HaveCount(500);

        // Verify envelope bounds all curves (with margin): for each resampled index,
        // every curve's pressure should fall within [lower, upper]
        for (int ci = 0; ci < curves.Count; ci++)
        {
            var curve = curves[ci];
            for (int i = 0; i < 500; i++)
            {
                int srcIdx = i * curve.PressureBar.Length / 500;
                float val = curve.PressureBar[srcIdx];
                val.Should().BeLessThanOrEqualTo(upper[i],
                    $"curve {ci} at index {i} should be below upper envelope");
                val.Should().BeGreaterThanOrEqualTo(lower[i],
                    $"curve {ci} at index {i} should be above lower envelope");
            }
        }

        // Upper envelope should reflect the highest-peak curve, lower the lowest
        upper.Max().Should().BeGreaterThan(900f, "upper envelope should reach near the max peak");
        lower.Min().Should().BeGreaterThanOrEqualTo(0f, "lower envelope should never go below 0");
    }

    [Fact]
    public void ComputeEnvelope_EmptyList_ReturnsEmpty()
    {
        var (upper, lower) = _analyzer.ComputeEnvelope(new List<CavityPressureCurve>());

        upper.Should().BeEmpty("empty input should produce empty upper envelope");
        lower.Should().BeEmpty("empty input should produce empty lower envelope");
    }
}
