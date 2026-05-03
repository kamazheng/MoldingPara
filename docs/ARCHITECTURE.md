# MoldingPara 系统架构文档

## 1. 架构概览

### 合并式边缘架构

```
[注塑机 / 模拟器(DAQ)]
   | 只发布原始数据，不做质量判定
   | MQTT (压力流 QoS0 + 周期汇总 QoS1)
   v
[桌面HMI Desktop — 内嵌边缘计算引擎]
   |── 嵌入式质量引擎 QualityEngine (来自 EdgeAgent)
   |     |── 参数规格限检查 (LSL/USL + 10%警告区)
   |     |── 型腔传感器故障检测
   |     |── 置信度评分 + Fail-Safe 降级
   |     └── 发布 quality/decision 到 MQTT (供 Server 消费)
   |── SPC 统计过程控制 (完整8条西电规则 + Cp/Cpk)
   |── 实时示波器 (多通道分块流)
   |── 过程窗口 (包络监控)
   |── 质量看板
   |── 报警日志 + 分拣状态
   |── 模具配置管理 (规格限唯一真相源)
   └── 设置
        | MQTT (QoS 1)
        v
[中央服务器 Server]
   |-- 内嵌 MQTT Broker (MQTTnet)
   |-- MQTT 数据接入 (MqttIngestionService)
   |-- 机台注册表 (MachineRegistry)
   |-- 模次环形缓存 (CycleStore, 200/机)
   |-- SignalR 实时推送 (MachineHub)
   |-- REST API
   +-- Blazor 仪表盘 (7个页面)
```

> **架构决策：EdgeAgent 合并入 Desktop（2026-05）**
> 原始架构中 EdgeAgent 作为独立后台服务运行，Desktop 仅做展示。
> 合并原因：两者职责重叠（质量判定、SPC 各实现一套），配置不同步，部署复杂。
> 合并后 Desktop 既是操作员界面，也是边缘计算节点。核心质量评估逻辑
> 封装在 `QualityEngine` 服务中（源自 EdgeAgent 的 `LocalQualityEvaluator`），
> 仍通过 MQTT 发布决策结果供 Server 消费。
> 原 `MoldingPara.EdgeAgent` 项目保留作为无头部署的备选方案。

### 关注点分离原则
- **数据采集层**（模拟器/DAQ）：只发布原始数据（压力曲线 + 工艺参数），不做任何质量判定
- **边缘计算+展示层**（Desktop）：质量评估、SPC分析、分拣决策、操作员界面
- **中心聚合层**（Server）：历史存储、趋势分析、多机汇总看板
- 从模拟器切换到真实硬件 DAQ 时，只需替换数据源，质量评估逻辑不受影响

## 2. 项目结构

| 项目 | 类型 | 职责 |
|------|------|------|
| `MoldingPara.Domain` | 类库 | 领域实体、接口、业务服务 (零外部依赖) |
| `MoldingPara.Shared` | 类库 | DTO、MQTT消息定义、主题注册 |
| `MoldingPara.Infrastructure` | 类库 | MQTT客户端封装 |
| `MoldingPara.Simulator` | 控制台 | 虚拟注塑机模拟器 (开发/演示) |
| `MoldingPara.EdgeAgent` | 控制台 | 边缘计算代理 (每台机附近部署) |
| `MoldingPara.EdgeAgent.Desktop` | Avalonia桌面 | 操作员监控界面 (HMI) |
| `MoldingPara.Server` | ASP.NET Core | 中央服务器 + Blazor仪表盘 |

## 3. MQTT 主题契约

| 主题 | 发布者 | QoS | 说明 |
|------|--------|-----|------|
| `molding/{id}/cavity/pressure/live` | 模拟器/DAQ | 0 | 型腔压力实时流（100Hz, 10点/块, 100ms间隔） |
| `molding/{id}/machine/live` | 模拟器/DAQ | 0 | 机器参数实时流（注射压力、注射速度等） |
| `molding/{id}/cycle/raw` | 模拟器/DAQ | 1 | 原始周期汇总（不含质量判定） |
| `molding/{id}/cycle/completed` | (已废弃) | 1 | 旧版周期完成（含质量判定），保留向后兼容 |
| `molding/{id}/quality/decision` | EdgeAgent | 1 | 质量判定结果（Good/Suspect/Scrap + 置信度 + 违规列表） |
| `molding/{id}/command/sort` | EdgeAgent | 0 | 分拣命令（极低延迟路径，不等ACK） |
| `molding/{id}/cycle/enriched` | EdgeAgent | 1 | 加工后周期数据（原始+质量决策）→ Server |
| `molding/{id}/heartbeat` | 模拟器 | 0 | 机器心跳（每10模次） |
| `molding/{id}/status` | 模拟器 | 0 (retain) | 机器在线/离线状态 |
| `edge/{agentId}/heartbeat` | EdgeAgent | 0 | 边缘代理心跳（每30秒） |
| `edge/{agentId}/config/update` | Server | 1 | 配置更新推送（监控限值等） |
| `molding/{id}/spc/alarm` | EdgeAgent | 1 | SPC报警 |

### 分块流协议（型腔压力 pressure/live）
```json
{
  "Cavity": 1,
  "SensorPosition": "NearGate",
  "SensorIndex": 1,
  "CycleId": 12345,
  "ChunkIndex": 3,
  "IsFirst": false,
  "IsLast": false,
  "Pressures": [120.5, 135.2, ...],
  "TimeOffsets": [300.0, 310.0, ...],
  "Phase": "Inject",
  "Timestamp": "2026-05-01T..."
}
```

### 机器参数流协议（machine/live）
```json
{
  "ParameterName": "InjPressure",
  "Unit": "Bar",
  "CycleId": 12345,
  "ChunkIndex": 3,
  "IsFirst": false,
  "IsLast": false,
  "Values": [156.2, 160.1, ...],
  "TimeOffsets": [300.0, 310.0, ...],
  "Phase": "Inject",
  "Timestamp": "2026-05-01T..."
}
```

### 原始周期汇总协议（cycle/raw）
包含：MachineId, CycleId, CycleNumber, CycleTimeSeconds, 注射/保压/冷却参数, 温度, 缓冲量, CavityFeatures[]（含多传感器特征）。**不含**质量判定字段。

## 4. 多穴多传感器支持

- 每台注塑机支持 1-64 个型腔
- 每个型腔可安装多个压力传感器：
  - NearGate（近浇口，factor=1.0，无延迟）
  - FarGate（远浇口，factor=0.70-0.85，delay=20-80ms）
  - Center（中部）、Runner（流道）
- PressureLivePayload 通过 `SensorPosition` + `SensorIndex` 区分
- 远浇口传感器自动应用压力衰减（物理模拟熔体沿流道的压力损失）和到达延迟

## 5. 数据流 — 模次生命周期

```
1. 传感器采样 (1kHz)
   → 原始压力数组 float[] + 机器参数

2. 信号调理 (CavityPressureAnalyzer)
   |→ 基线漂移补偿 (中值减除)
   |→ 噪声滤波 (5点移动平均)
   +→ 特征值提取 (峰值/填充时间/AUC/浇口冻结)

3. 实时流传输 (模拟器 → MQTT)
   → 型腔压力: 1000Hz降采样至100Hz, 10点/块, 100ms间隔
   → 机器参数: 同步流传输（注射压力、注射速度）

4. 边缘质量评估 (EdgeAgent, CycleProcessor, <50ms)
   |→ 参数限值检查 (注射压力/残量/温度...)
   |→ 型腔压力限值检查 (峰值/AUC/填充时间)
   |→ 传感器故障检测
   +→ 决策: Good/Suspect/Scrap + 置信度 + 违规列表

5. 分拣命令 (<50ms端到端, QoS 0)
   → MQTT → 分拣机构

6. SPC检查 (LocalSpcEngine)
   |→ I-MR控制图 + 8条西电规则
   |→ EWMA早期漂移检测 (lambda=0.2)
   +→ Cp/Cpk/Ppk能力指数

7. 中央汇总 (Server)
   → SignalR → 浏览器/仪表盘
```

## 6. 领域模型

### 核心实体
- **InjectionMachine** — 机台状态、规格、活跃模具
- **InjectionCycle** — 单个模次的完整数据 (参数+压力+质量+分拣)
- **CavityPressureCurve** — 时间域压力曲线 (float[] + 时间戳)
- **QualityDecision** — 质量判定结果 + 违规列表 + 决策延迟
- **ControlChart** — SPC控制图 (I-MR) + 报警列表
- **ProcessCapability** — 过程能力 (Cp/Cpk/Pp/Ppk)

### 关键接口
- `IQualityEvaluator` — 质量评估策略
- `ISpcCalculator` — SPC计算引擎 (I-MR + EWMA)
- `ICavityPressureAnalyzer` — 压力曲线分析 (特征提取 + 包络监控)

## 7. 信号处理管道

```
原始压力 float[]
    |
    v CompensateBaselineDrift()
    |  取前50个静默样本的中值, 全曲线减除
    v
    | ApplyNoiseFilter(windowSize=5)
    |  5点移动平均 (1kHz下等效5ms平滑)
    v
 ExtractFeatures()
    |→ 峰值压力 + 达峰时间
    |→ 填充时间 (5bar阈值 → 峰值)
    |→ 曲线面积 AUC (梯形积分)
    |→ 浇口冻结时间 (二阶导数符号变化)
    +→ 最大压降率
```

## 8. SPC引擎

### 控制图类型
| 类型 | 状态 | 说明 |
|------|------|------|
| I-MR | 已实现 | 单值-移动极差 (主力) |
| EWMA | 已实现 | lambda=0.2, 检测0.5-1.5 sigma漂移 |
| X-bar/R | 枚举定义 | 需子组数据 |
| CUSUM | 枚举定义 | 计划中 |

### 西电规则 (全部8条)
1. 任意点超出3 sigma (UCL/LCL)
2. 连续9点在均值同侧
3. 连续6点单调趋势
4. 连续14点交替升降
5. 连续3点中2点超出2 sigma
6. 连续5点中4点超出1 sigma (同侧)
7. 连续15点在1 sigma内 (过控)
8. 连续8点在1 sigma外 (双峰/混合)

### 过程能力指数
- **Cp** = (USL - LSL) / (6 * sigma_within) — 潜在能力
- **Cpk** = min((USL - mean), (mean - LSL)) / (3 * sigma_within) — 实际能力
- **Pp/Ppk** — 使用总体 sigma 的性能指数

## 9. 包络监控

```
ComputeEnvelope(goodCurves, 500)
    |→ 重采样所有合格曲线到统一500点
    |→ 逐点取 max/min → 上/下包络线
    +→ 添加3%余量 (防止正常变异误报)

判定: 当前曲线任意点超出包络 → 异常
```

## 10. 性能指标

| 指标 | 目标 | 实现方式 |
|------|------|---------|
| 特征提取 | <1ms/曲线 | 纯数组运算, 无GC分配 |
| 质量评估 | <5ms | 本地评估, 无网络调用 |
| 分拣延迟 | <50ms | 边缘计算 + MQTT QoS 0 |
| 实时渲染 | 100Hz | 10点/包 x 100ms间隔 |
| 支持机台 | 500+ | MQTT扇出 + 内存缓存 |

## 11. 测试架构

| 测试项目 | 测试数 | 覆盖范围 |
|---------|--------|---------|
| MoldingPara.Domain.Tests | 53 | SPC、压力分析、信号调理、质量判定、包络监控 |
| MoldingPara.EdgeAgent.Tests | 27 | 质量评估、限值检查、传感器故障、CycleProcessor集成、MQTT主题一致性 |
| MoldingPara.Server.Tests | 27 | 机台注册表、模次缓存、MQTT路由 |
| MoldingPara.Simulator.Tests | 42 | 压力生成、参数生成、故障注入、阶段模型 |

## 12. SignalR Hub (MachineHub)
- `SubscribeToPlantOverview` — 订阅全厂概览
- `SubscribeToMachine(machineId)` — 订阅单机详情
- `OnCycleCompleted(CycleDto)` — 模次完成通知
- `OnHeartbeat(MachineStatusDto)` — 心跳更新
