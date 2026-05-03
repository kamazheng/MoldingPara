using FluentAssertions;
using MoldingPara.Shared.Messages;
using Xunit;

namespace MoldingPara.EdgeAgent.Tests;

/// <summary>
/// MQTT 主题常量和生成方法的单元测试。
/// 确保所有主题字符串格式与架构文档中的 MQTT 契约一致，
/// 防止因拼写错误或重构导致消息路由失败。
/// </summary>
public class MqttTopicsTests
{
    // ── 上行数据主题（边缘 → 服务器）────────────────────────────────────────────

    [Fact]
    public void CycleRaw_应生成正确主题格式()
    {
        MqttTopics.CycleRaw("IMM-001").Should().Be("molding/IMM-001/cycle/raw");
    }

    [Fact]
    public void QualityDecision_应生成正确主题格式()
    {
        MqttTopics.QualityDecision("IMM-002").Should().Be("molding/IMM-002/quality/decision");
    }

    [Fact]
    public void CycleEnriched_应生成正确主题格式()
    {
        MqttTopics.CycleEnriched("IMM-003").Should().Be("molding/IMM-003/cycle/enriched");
    }

    [Fact]
    public void MachineLive_应生成正确主题格式()
    {
        MqttTopics.MachineLive("IMM-001").Should().Be("molding/IMM-001/machine/live");
    }

    [Fact]
    public void CavityPressureLive_应生成正确主题格式()
    {
        MqttTopics.CavityPressureLive("IMM-001").Should().Be("molding/IMM-001/cavity/pressure/live");
    }

    [Fact]
    public void SortingCommand_应生成正确主题格式()
    {
        MqttTopics.SortingCommand("IMM-001").Should().Be("molding/IMM-001/command/sort");
    }

    // ── 边缘代理专用主题（edge/ 前缀）────────────────────────────────────────────

    [Fact]
    public void EdgeHeartbeat_应使用edge前缀而非molding()
    {
        MqttTopics.EdgeHeartbeat("EDGE-01").Should().Be("edge/EDGE-01/heartbeat");
    }

    [Fact]
    public void EdgeConfigUpdate_应使用edge前缀()
    {
        MqttTopics.EdgeConfigUpdate("EDGE-01").Should().Be("edge/EDGE-01/config/update");
    }

    // ── 通配符常量 ─────────────────────────────────────────────────────────────

    [Fact]
    public void AllCyclesRaw_通配符格式正确()
    {
        MqttTopics.AllCyclesRaw.Should().Be("molding/+/cycle/raw");
    }

    [Fact]
    public void AllQualityDecisions_通配符格式正确()
    {
        MqttTopics.AllQualityDecisions.Should().Be("molding/+/quality/decision");
    }

    [Fact]
    public void AllMachineLive_通配符格式正确()
    {
        MqttTopics.AllMachineLive.Should().Be("molding/+/machine/live");
    }

    [Fact]
    public void AllCyclesEnriched_通配符格式正确()
    {
        MqttTopics.AllCyclesEnriched.Should().Be("molding/+/cycle/enriched");
    }

    [Fact]
    public void AllEdgeHeartbeats_通配符格式正确()
    {
        MqttTopics.AllEdgeHeartbeats.Should().Be("edge/+/heartbeat");
    }

    [Fact]
    public void AllCavityPressureLive_通配符格式正确()
    {
        MqttTopics.AllCavityPressureLive.Should().Be("molding/+/cavity/pressure/live");
    }

    [Fact]
    public void AllMolding_全局通配符格式正确()
    {
        MqttTopics.AllMolding.Should().Be("molding/#");
    }
}
