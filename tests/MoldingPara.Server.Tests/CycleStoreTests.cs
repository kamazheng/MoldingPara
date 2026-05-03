using Xunit;
using FluentAssertions;
using MoldingPara.Server.Services;
using MoldingPara.Shared.DTOs;

namespace MoldingPara.Server.Tests;

public class CycleStoreTests
{
    private static CycleDto MakeCycle(string machineId, int cycleNum, string quality = "Good") => new CycleDto
    {
        MachineId = machineId,
        CycleNumber = cycleNum,
        CycleId = cycleNum,
        QualityResult = quality,
        SortingBin = quality == "Good" ? 1 : quality == "Suspect" ? 3 : 2,
        InjectionPressureBar = 850,
        CycleTimeSeconds = 28.5,
        CycleStartTime = DateTimeOffset.UtcNow
    };

    [Fact]
    public void AddCycle_ThenGet_ReturnsInInsertedOrder()
    {
        var store = new CycleStore();
        store.AddCycle(MakeCycle("IMM-001", 1));
        store.AddCycle(MakeCycle("IMM-001", 2));
        store.AddCycle(MakeCycle("IMM-001", 3));

        var cycles = store.GetRecentCycles("IMM-001", 10);
        cycles.Should().HaveCount(3);
        cycles[0].CycleNumber.Should().Be(3, "most recent first");
        cycles[2].CycleNumber.Should().Be(1, "oldest last");
    }

    [Fact]
    public void AddCycle_ExceedsMaxPerMachine_OldestEvicted()
    {
        var store = new CycleStore();
        // Add 205 cycles (max is 200)
        for (int i = 1; i <= 205; i++)
            store.AddCycle(MakeCycle("IMM-001", i));

        var cycles = store.GetRecentCycles("IMM-001", 300);
        cycles.Should().HaveCount(200, "ring buffer caps at 200");
        cycles[0].CycleNumber.Should().Be(205, "newest first");
        cycles[199].CycleNumber.Should().Be(6, "oldest kept (205-199=6)");
    }

    [Fact]
    public void GetRecentCycles_UnknownMachine_ReturnsEmpty()
    {
        var store = new CycleStore();
        store.GetRecentCycles("UNKNOWN", 10).Should().BeEmpty();
    }

    [Fact]
    public void AddCycle_MultipleMachines_Isolated()
    {
        var store = new CycleStore();
        store.AddCycle(MakeCycle("IMM-001", 1));
        store.AddCycle(MakeCycle("IMM-001", 2));
        store.AddCycle(MakeCycle("IMM-002", 10));

        store.GetRecentCycles("IMM-001", 10).Should().HaveCount(2);
        store.GetRecentCycles("IMM-002", 10).Should().HaveCount(1);
        store.GetRecentCycles("IMM-002", 10)[0].CycleNumber.Should().Be(10);
    }

    [Fact]
    public void GetAllRecentCycles_AggregatesAllMachines()
    {
        var store = new CycleStore();
        store.AddCycle(MakeCycle("IMM-001", 1));
        store.AddCycle(MakeCycle("IMM-001", 2));
        store.AddCycle(MakeCycle("IMM-002", 10));
        store.AddCycle(MakeCycle("IMM-003", 100));

        var all = store.GetAllRecentCycles(5);
        all.Should().HaveCount(4, "2 from IMM-001 + 1 from IMM-002 + 1 from IMM-003");
    }

    [Fact]
    public void AddCycle_ConcurrentWrites_ThreadSafe()
    {
        var store = new CycleStore();
        var tasks = Enumerable.Range(0, 10).Select(t =>
            Task.Run(() =>
            {
                for (int i = 0; i < 20; i++)
                    store.AddCycle(MakeCycle($"IMM-{t:D3}", i));
            })).ToArray();

        Task.WaitAll(tasks);

        // No exception = thread safe; verify each machine has its cycles
        for (int t = 0; t < 10; t++)
        {
            var cycles = store.GetRecentCycles($"IMM-{t:D3}", 100);
            cycles.Should().HaveCount(20);
        }
    }

    [Fact]
    public void AddScrapCycle_QualityResultPreserved()
    {
        var store = new CycleStore();
        store.AddCycle(MakeCycle("IMM-001", 1, "Scrap"));
        store.AddCycle(MakeCycle("IMM-001", 2, "Good"));
        store.AddCycle(MakeCycle("IMM-001", 3, "Suspect"));

        var cycles = store.GetRecentCycles("IMM-001", 5);
        cycles[0].QualityResult.Should().Be("Suspect");
        cycles[1].QualityResult.Should().Be("Good");
        cycles[2].QualityResult.Should().Be("Scrap");
        cycles[0].SortingBin.Should().Be(3, "Suspect → Bin 3");
        cycles[2].SortingBin.Should().Be(2, "Scrap → Bin 2");
    }
}
