using Xunit;
using FluentAssertions;
using MoldingPara.Domain.Entities.Cycle;
using MoldingPara.Domain.Services;

namespace MoldingPara.Domain.Tests;

public class EnvelopeMonitoringTests
{
    private readonly CavityPressureAnalyzer _analyzer = new();

    private static CavityPressureCurve BuildCurve(float peakPressure, int sampleCount = 1000)
    {
        var times = new float[sampleCount];
        var pressures = new float[sampleCount];
        float dt = 1f; // 1ms per sample

        for (int i = 0; i < sampleCount; i++)
        {
            times[i] = i * dt;
            float t = i * dt / 1000f; // seconds
            if (t < 0.3f)
                pressures[i] = peakPressure * (1f / (1f + MathF.Exp(-20f * (t / 0.3f - 0.5f))));
            else if (t < 0.7f)
                pressures[i] = peakPressure * 0.7f;
            else
                pressures[i] = Math.Max(0f, peakPressure * 0.6f * MathF.Exp(-(t - 0.7f) / 0.3f));
        }

        return new CavityPressureCurve
        {
            TimestampsMs = times,
            PressureBar = pressures,
            SampleCount = sampleCount,
            SamplingRateHz = 1000
        };
    }

    [Fact]
    public void ComputeEnvelope_ThreeCurves_EnvelopeBoundsAll()
    {
        var curves = new List<CavityPressureCurve>
        {
            BuildCurve(700f),
            BuildCurve(800f),
            BuildCurve(900f)
        };

        var (upper, lower) = _analyzer.ComputeEnvelope(curves, resampledLength: 200);

        upper.Should().HaveCount(200);
        lower.Should().HaveCount(200);

        // Every point of every curve should be within the envelope (after resampling + margin)
        foreach (var curve in curves)
        {
            for (int i = 0; i < 200; i++)
            {
                int srcIdx = i * curve.PressureBar.Length / 200;
                float val = curve.PressureBar[srcIdx];
                val.Should().BeLessThanOrEqualTo(upper[i]);
                val.Should().BeGreaterThanOrEqualTo(lower[i]);
            }
        }
    }

    [Fact]
    public void ComputeEnvelope_TenCurves_WidensWithVariation()
    {
        // 10 curves from 500 bar to 950 bar peak
        var narrowCurves = new List<CavityPressureCurve>
        {
            BuildCurve(740f),
            BuildCurve(750f),
            BuildCurve(760f)
        };
        var wideCurves = new List<CavityPressureCurve>();
        for (int i = 0; i < 10; i++)
            wideCurves.Add(BuildCurve(500f + i * 50f)); // 500..950

        var (narrowUpper, narrowLower) = _analyzer.ComputeEnvelope(narrowCurves, 100);
        var (wideUpper, wideLower) = _analyzer.ComputeEnvelope(wideCurves, 100);

        // Wide set should produce wider envelope bands
        // Compare at index 15 (during fill phase where differences are most visible)
        float narrowBand = narrowUpper[15] - narrowLower[15];
        float wideBand = wideUpper[15] - wideLower[15];
        wideBand.Should().BeGreaterThan(narrowBand,
            "more varied curves should produce a wider envelope");
    }

    [Fact]
    public void ComputeEnvelope_SingleCurve_EnvelopeHasMarginAroundCurve()
    {
        var curve = BuildCurve(800f);
        var (upper, lower) = _analyzer.ComputeEnvelope(new List<CavityPressureCurve> { curve }, 200);

        upper.Should().HaveCount(200);
        lower.Should().HaveCount(200);

        // With a single curve, upper and lower should be curve + margin and curve - margin
        for (int i = 0; i < 200; i++)
        {
            int srcIdx = i * curve.PressureBar.Length / 200;
            float val = curve.PressureBar[srcIdx];
            // Upper should be >= val (with margin)
            upper[i].Should().BeGreaterThanOrEqualTo(val);
            // Lower should be <= val (with margin)
            lower[i].Should().BeLessThanOrEqualTo(val);
        }
    }

    [Fact]
    public void ComputeEnvelope_VerifiesThreePercentMargin()
    {
        // With two identical curves, the raw range is zero, so margin = max(0 * 0.03, 1) = 1 bar
        var curve = BuildCurve(800f);
        var curves = new List<CavityPressureCurve> { curve, curve };

        var (upper, lower) = _analyzer.ComputeEnvelope(curves, 100);

        // For identical curves: upper = value + 1, lower = max(0, value - 1)
        for (int i = 0; i < 100; i++)
        {
            int srcIdx = i * curve.PressureBar.Length / 100;
            float val = curve.PressureBar[srcIdx];
            float expectedUpper = val + 1f; // margin = max(0 * 0.03, 1) = 1
            float expectedLower = Math.Max(0f, val - 1f);
            upper[i].Should().BeApproximately(expectedUpper, 0.01f,
                $"upper at {i} should be value + 1 bar margin");
            lower[i].Should().BeApproximately(expectedLower, 0.01f,
                $"lower at {i} should be value - 1 bar margin (floored at 0)");
        }
    }

    [Fact]
    public void ComputeEnvelope_LowerBound_NeverNegative()
    {
        // Curves with low pressure values near zero
        var curve = BuildCurve(50f); // low peak so tail goes to ~0
        var (upper, lower) = _analyzer.ComputeEnvelope(new List<CavityPressureCurve> { curve }, 300);

        lower.Should().AllSatisfy(v => v.Should().BeGreaterThanOrEqualTo(0f,
            "lower envelope should never go negative"));
    }

    [Fact]
    public void ComputeEnvelope_DifferentLengthCurves_HandledCorrectly()
    {
        // Curves with different sample counts should still produce valid envelope
        var curve500 = BuildCurve(800f, sampleCount: 500);
        var curve1000 = BuildCurve(800f, sampleCount: 1000);
        var curve2000 = BuildCurve(800f, sampleCount: 2000);

        var curves = new List<CavityPressureCurve> { curve500, curve1000, curve2000 };
        var (upper, lower) = _analyzer.ComputeEnvelope(curves, 100);

        upper.Should().HaveCount(100);
        lower.Should().HaveCount(100);
        // All values should be finite and non-negative
        upper.Should().AllSatisfy(v => float.IsFinite(v).Should().BeTrue());
        lower.Should().AllSatisfy(v =>
        {
            float.IsFinite(v).Should().BeTrue();
            v.Should().BeGreaterThanOrEqualTo(0f);
        });
    }

    [Fact]
    public void ComputeEnvelope_UpperAlwaysAboveLower()
    {
        var curves = new List<CavityPressureCurve>();
        var rng = new Random(42);
        for (int c = 0; c < 7; c++)
            curves.Add(BuildCurve(600f + (float)(rng.NextDouble() * 400)));

        var (upper, lower) = _analyzer.ComputeEnvelope(curves, 250);

        for (int i = 0; i < 250; i++)
        {
            upper[i].Should().BeGreaterThanOrEqualTo(lower[i],
                $"upper envelope should always be >= lower at index {i}");
        }
    }
}
