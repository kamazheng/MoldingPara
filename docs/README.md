# MoldingPara - 注塑机型腔压力及参数监控系统

## 系统概述

MoldingPara 是一套完整的工业级注塑机型腔压力及参数监控、产品自动分拣系统，可替代 Kistler CoMo Injection、RJG eDart 等商用方案。

### 核心优势

| 特性 | 商用方案 | MoldingPara |
|------|---------|-------------|
| 架构 | 封闭私有 | 开放可定制 |
| 型腔压力采样 | 1-2kHz | 1kHz（可扩展） |
| 分拣决策延迟 | ~100ms | <50ms（边缘计算）|
| 支持机台数 | 单台/小集群 | 500+（中心+边缘） |
| SPC算法 | 基础控制图 | 8条西电规则+EWMA漂移检测 |
| 信号调理 | 硬件滤波 | 软件降噪+基线漂移补偿 |
| 离线能力 | 无 | 边缘节点完全离线运行 |
| 费用 | 高昂（每台授权） | 自研，无授权费 |

> 详细对比请参阅 [COMPARISON.md](COMPARISON.md) — 与 Kistler CoMo / RJG eDart 全面对比分析

## 架构设计

```
[注塑机] → OPC-UA → [边缘代理 EdgeAgent]
                           ↓
                    信号调理(降噪+基线补偿)
                    特征值提取(~0.3ms)
                    本地质量评估(<10ms)
                    本地SPC检查(I-MR+EWMA)
                    分拣命令输出(<50ms)
                           ↓ MQTT (QoS 1)
                    [中央服务器 Server]
                           ↓
                    SignalR实时推送
                           ↓
                    [Blazor仪表盘 / Avalonia桌面端]
```

> 完整架构文档请参阅 [ARCHITECTURE.md](ARCHITECTURE.md) — 含数据流、领域模型、MQTT主题、SPC引擎详解

## 项目结构

```
MoldingParaProject/
├── src/
│   ├── MoldingPara.Domain/            # 领域模型、接口、业务逻辑
│   ├── MoldingPara.Shared/            # 共享DTO、MQTT主题定义
│   ├── MoldingPara.Infrastructure/    # MQTT客户端、持久化
│   ├── MoldingPara.Simulator/         # 硬件模拟器（开发/测试用）
│   ├── MoldingPara.EdgeAgent/         # 边缘代理（每台机附近部署）
│   ├── MoldingPara.EdgeAgent.Desktop/ # 边缘桌面客户端（Avalonia）
│   └── MoldingPara.Server/            # 中央服务器 + Blazor仪表盘
├── tests/
│   ├── MoldingPara.Domain.Tests/
│   ├── MoldingPara.EdgeAgent.Tests/
│   └── MoldingPara.Server.Tests/
└── docker-compose.yml
```

## 快速启动（开发环境）

### 前置条件
- .NET 10 SDK
- Docker Desktop（可选，用于MQTT broker）

### 1. 启动嵌入式MQTT + 中央服务器

```bash
cd src/MoldingPara.Server
dotnet run
# 访问 http://localhost:5000
```

### 2. 启动模拟器（另一终端）

```bash
cd src/MoldingPara.Simulator
dotnet run
# 默认启动5台虚拟注塑机，持续发送数据
```

### 3. 启动边缘代理（可选）

```bash
cd src/MoldingPara.EdgeAgent
dotnet run
# 处理 IMM-001, IMM-002, IMM-003 的分拣决策
```

## 型腔压力曲线说明

模拟器生成物理真实的型腔压力曲线，分为三个阶段：

1. **填充阶段**：压力从0快速上升（S形曲线），模拟熔体充满型腔
2. **保压阶段**：压力保持在设定值，缓慢衰减（材料固化）
3. **冷却阶段**：压力指数衰减至大气压

### 支持的故障场景

| 故障类型 | 英文 | 型腔压力特征 | 分拣结果 |
|---------|------|------------|---------|
| 短射 | ShortShot | 峰值<35%正常值 | 废品 |
| 飞边 | Flash | 峰值>135%正常值 | 废品 |
| 缩痕 | SinkMark | 保压压力降低 | 可疑 |
| 翘曲 | Warpage | 温度异常+曲线偏移 | 可疑 |
| 浇口拉丝 | GateStringing | 保压段噪声增大 | 可疑 |
| 传感器失效 | SensorFailure | 压力全为0 | 废品（停机） |

## SPC统计过程控制

系统实现了**完整8条西电规则**（Western Electric Rules）+ **EWMA漂移检测**：

- **规则1**：任意点超出3σ控制限
- **规则2**：连续9点在均值同侧
- **规则3**：连续6点单调递增或递减
- **规则4**：连续14点交替上下波动
- **规则5**：连续3点中有2点超出2σ
- **规则6**：连续5点中有4点超出1σ
- **规则7**：连续15点在1σ以内（过程停滞）
- **规则8**：连续8点在1σ以外（双峰分布）
- **EWMA**：指数加权移动平均（λ=0.2），灵敏于0.5-1.5σ小偏移漂移检测

过程能力指数：Cp/Cpk/Pp/Ppk，自动分级（Excellent/Capable/Marginal/Incapable）。

## 性能指标

| 指标 | 目标值 | 实测 |
|------|-------|------|
| 特征值提取（每曲线） | <1ms | ~0.3ms |
| 质量评估（每模次） | <5ms | ~1ms |
| 分拣命令输出（端到端） | <50ms | <15ms |
| MQTT吞吐量 | >1000模次/秒 | 待测 |
| 支持机台数 | 500+ | 架构支持 |

## 监控参数说明

### 机器参数
- 注射压力、注射速度、切换位置
- 保压压力、保压时间
- 料筒各区温度（1-5区）、喷嘴温度
- 模具温度（固定侧/移动侧）
- 冷却时间、塑化背压、螺杆转速
- **残量（缓冲量）**：最关键的质量指标之一

### 型腔压力特征值（KPI）
- 峰值压力
- 达峰时间
- 填充时间
- 曲线面积（AUC）
- 浇口冻结时间
- 保压末端压力

## 新增功能

| 功能 | 说明 | 关键实现 |
|------|------|---------|
| **EWMA漂移检测** | 指数加权移动平均控制图，λ=0.2可检测0.5-1.5σ小偏移 | `SpcCalculator.ComputeEwma()` |
| **信号调理** | 移动平均降噪（5点窗口@1kHz）+ 基线漂移自动补偿 | `CavityPressureAnalyzer.ApplyNoiseFilter()` / `CompensateBaselineDrift()` |
| **包络线监控** | 基于良品曲线集自动生成上下包络带（含3%余量），实时比对 | `CavityPressureAnalyzer.ComputeEnvelope()` |
| **决策延迟追踪** | 精确记录每次质量判定耗时，超10ms自动警告 | `QualityDecision.DecisionLatencyMs` |
| **分块实时示波器** | 型腔压力曲线分块传输，SignalR推送至前端实时显示 | `OnCavityPressureLive` SignalR事件 |
| **多型腔支持** | 每个型腔独立的压力记录、特征值提取和限值检查 | `CavityPressureRecord` + 型腔上下文限值 |
| **阶段标记** | 填充结束（FillTimeMs）、峰值（TimeToPeakMs）、浇口冻结（GateFreezingTimeMs） | `CavityPressureFeatures` |

## 详细文档

| 文档 | 内容 |
|------|------|
| [ARCHITECTURE.md](ARCHITECTURE.md) | 系统架构、数据流、领域模型、MQTT主题、SPC引擎、信号处理管道 |
| [COMPARISON.md](COMPARISON.md) | 与Kistler CoMo / RJG eDart全面功能对比、优势分析、待改进项 |

## 许可证

内部项目 - 版权所有
