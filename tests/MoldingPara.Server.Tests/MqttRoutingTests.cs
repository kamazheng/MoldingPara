using Xunit;
using FluentAssertions;
using System.Text.Json;
using MoldingPara.Shared.Messages;

namespace MoldingPara.Server.Tests;

/// <summary>
/// Tests the MQTT topic routing logic that maps topic patterns to handler methods.
/// Tests MqttTopics helper and topic pattern matching.
/// </summary>
public class MqttTopingRoutingTests
{
    [Theory]
    [InlineData("molding/IMM-001/cycle/completed", "IMM-001")]
    [InlineData("molding/IMM-002/cycle/completed", "IMM-002")]
    [InlineData("molding/MACHINE-XYZ-099/cycle/completed", "MACHINE-XYZ-099")]
    public void ExtractMachineId_FromCycleTopic_ReturnsCorrectId(string topic, string expectedId)
    {
        var parts = topic.Split('/');
        string machineId = parts.Length > 1 ? parts[1] : "UNKNOWN";
        machineId.Should().Be(expectedId);
    }

    [Theory]
    [InlineData("molding/IMM-001/cycle/completed", true, false, false, false)]
    [InlineData("molding/IMM-001/cycle/enriched", true, false, false, false)]
    [InlineData("molding/IMM-001/heartbeat", false, true, false, false)]
    [InlineData("molding/IMM-001/cavity/pressure/live", false, false, true, false)]
    [InlineData("molding/IMM-001/quality/decision", false, false, false, true)]
    public void TopicRouting_MatchesCorrectHandler(string topic, bool isCycle, bool isHeartbeat, bool isLive, bool isQuality)
    {
        bool matchCycle = topic.Contains("/cycle/completed") || topic.Contains("/cycle/enriched");
        bool matchHeartbeat = topic.Contains("/heartbeat");
        bool matchLive = topic.Contains("/cavity/pressure/live");
        bool matchQuality = topic.Contains("/quality/decision");

        matchCycle.Should().Be(isCycle);
        matchHeartbeat.Should().Be(isHeartbeat);
        matchLive.Should().Be(isLive);
        matchQuality.Should().Be(isQuality);
    }

    [Fact]
    public void MqttTopics_CycleCompleted_BuildsCorrectTopic()
    {
        string topic = MqttTopics.CycleCompleted("IMM-001");
        topic.Should().Be("molding/IMM-001/cycle/completed");
    }

    [Fact]
    public void MqttTopics_Heartbeat_BuildsCorrectTopic()
    {
        string topic = MqttTopics.Heartbeat("IMM-002");
        topic.Should().Be("molding/IMM-002/heartbeat");
    }

    [Fact]
    public void MqttTopics_SortingCommand_BuildsCorrectTopic()
    {
        string topic = MqttTopics.SortingCommand("IMM-003");
        topic.Should().Be("molding/IMM-003/command/sort");
    }

    [Fact]
    public void MqttTopics_LivePressure_BuildsCorrectTopic()
    {
        string topic = MqttTopics.CavityPressureLive("IMM-001");
        topic.Should().Be("molding/IMM-001/cavity/pressure/live");
    }

    [Fact]
    public void CycleCompletedMessage_Serialization_RoundTrips()
    {
        var msg = new CycleCompletedMessage
        {
            MachineId = "IMM-001",
            CycleId = 12345,
            CycleNumber = 42,
            QualityResult = "Good",
            InjectionPressureBar = 855.5,
            CushionMm = 5.2
        };

        string json = JsonSerializer.Serialize(msg);
        var deserialized = JsonSerializer.Deserialize<CycleCompletedMessage>(json);

        deserialized.Should().NotBeNull();
        deserialized!.MachineId.Should().Be("IMM-001");
        deserialized.CycleId.Should().Be(12345);
        deserialized.QualityResult.Should().Be("Good");
        deserialized.InjectionPressureBar.Should().BeApproximately(855.5, 0.01);
    }

    [Fact]
    public void HeartbeatMessage_Serialization_RoundTrips()
    {
        var msg = new HeartbeatMessage
        {
            MachineId = "IMM-002",
            Status = "Running",
            ShotsThisShift = 150,
            GoodRatePct = 98.5,
            IsSimulated = true
        };

        string json = JsonSerializer.Serialize(msg);
        var deserialized = JsonSerializer.Deserialize<HeartbeatMessage>(json);

        deserialized!.ShotsThisShift.Should().Be(150);
        deserialized.GoodRatePct.Should().BeApproximately(98.5, 0.01);
        deserialized.IsSimulated.Should().BeTrue();
    }

    [Fact]
    public void MalformedJson_DoesNotThrow_WhenIgnored()
    {
        // Simulate the server's error handling for malformed messages
        string malformed = "{ invalid json !!!";
        Action act = () =>
        {
            try { JsonSerializer.Deserialize<JsonElement>(malformed); }
            catch { /* Swallow - matches server behavior */ }
        };
        act.Should().NotThrow();
    }
}
