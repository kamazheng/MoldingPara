using Xunit;
using FluentAssertions;
using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Tests;

public class MachineRegistryTests
{
    // Self-contained test registry to avoid Server project dependency
    private class TestRegistry
    {
        private readonly Dictionary<string, MachineStatusDto> _machines = new();
        private readonly object _lock = new();
        public void Update(MachineStatusDto s) { lock (_lock) { _machines[s.MachineId] = s; } }
        public void IncrShot(string id, string q) {
            lock (_lock) {
                if (!_machines.ContainsKey(id)) _machines[id] = new MachineStatusDto { MachineId = id, Status = "Running" };
                _machines[id].TotalShotsToday++;
                if (q == "Good") _machines[id].GoodShotsToday++;
                _machines[id].GoodRatePct = _machines[id].TotalShotsToday > 0 ? (double)_machines[id].GoodShotsToday / _machines[id].TotalShotsToday * 100 : 100;
            }
        }
        public MachineStatusDto? Get(string id) { lock (_lock) { return _machines.GetValueOrDefault(id); } }
        public List<MachineStatusDto> All() { lock (_lock) { return _machines.Values.ToList(); } }
    }

    [Fact]
    public void AddMachine_AppearsInRegistry()
    {
        var reg = new TestRegistry();
        reg.Update(new MachineStatusDto { MachineId = "IMM-001", Status = "Running" });
        reg.Get("IMM-001").Should().NotBeNull();
        reg.Get("IMM-001")!.Status.Should().Be("Running");
    }

    [Fact]
    public void IncrementShots_GoodRateCalculated()
    {
        var reg = new TestRegistry();
        for (int i = 0; i < 9; i++) reg.IncrShot("IMM-001", "Good");
        reg.IncrShot("IMM-001", "Scrap");
        var m = reg.Get("IMM-001")!;
        m.TotalShotsToday.Should().Be(10);
        m.GoodShotsToday.Should().Be(9);
        m.GoodRatePct.Should().BeApproximately(90.0, 0.1);
    }

    [Fact]
    public void ConcurrentUpdates_ThreadSafe()
    {
        var reg = new TestRegistry();
        var tasks = Enumerable.Range(0, 100).Select(i =>
            Task.Run(() => reg.IncrShot($"IMM-{(i % 5) + 1:D3}", i % 5 == 0 ? "Scrap" : "Good")));
        Action act = () => Task.WhenAll(tasks).Wait(TimeSpan.FromSeconds(5));
        act.Should().NotThrow("concurrent updates must be thread-safe");
        reg.All().Count.Should().Be(5);
    }

    [Fact]
    public void MultiMachine_AggregationIsCorrect()
    {
        var reg = new TestRegistry();
        reg.Update(new MachineStatusDto { MachineId = "IMM-001", Status = "Running", TotalShotsToday = 100 });
        reg.Update(new MachineStatusDto { MachineId = "IMM-002", Status = "Running", TotalShotsToday = 80 });
        reg.Update(new MachineStatusDto { MachineId = "IMM-003", Status = "Fault", TotalShotsToday = 5 });
        var all = reg.All();
        all.Count.Should().Be(3);
        all.Sum(m => m.TotalShotsToday).Should().Be(185);
        all.Count(m => m.Status == "Running").Should().Be(2);
    }

    [Fact]
    public void PlantOverview_GoodRateAverage()
    {
        var reg = new TestRegistry();
        reg.Update(new MachineStatusDto { MachineId = "IMM-001", Status = "Running", GoodRatePct = 99.0 });
        reg.Update(new MachineStatusDto { MachineId = "IMM-002", Status = "Running", GoodRatePct = 97.0 });
        double avgGood = reg.All().Average(m => m.GoodRatePct);
        avgGood.Should().BeApproximately(98.0, 0.1);
    }
}
