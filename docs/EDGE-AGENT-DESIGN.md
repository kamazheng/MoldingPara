# 边缘代理设计要求文档

> **架构决策：EdgeAgent 合并入 Desktop（2026-05）**
>
> 原始架构中 EdgeAgent 作为独立后台服务运行，Desktop 仅做展示。
> 合并原因：两者职责重叠（质量判定、SPC 各实现一套），配置不同步，部署复杂。
> 合并后 Desktop 既是操作员界面，也是边缘计算节点。
>
> 核心质量评估逻辑封装在 `QualityEngine` 服务中（源自 EdgeAgent 的 `LocalQualityEvaluator`），
> 嵌入 Desktop 的 `MqttEdgeService`，在收到 `cycle/raw` 时立即执行质量评估，
> 并通过 MQTT 发布 `quality/decision` 供 Server 消费。
>
> 原 `MoldingPara.EdgeAgent` 项目保留作为无头部署的备选方案（如无需HMI的纯计算节点场景）。
>
> **合并清单（已完成）：**
> - `QualityEngine.cs` — 嵌入式质量引擎（参数限值检查 + 传感器故障检测 + 置信度计算 + Fail-Safe降级）
> - `MqttEdgeService.cs` — 在 `/cycle/raw` 处理中调用 `QualityEngine.Evaluate()`，本地评估后发布决策
> - `MainWindowViewModel.cs` — 创建并注入 `QualityEngine`，配方激活时刷新规格限
> - `QualityViewModel.cs` — 移除了重复的 `LocalQualityCheck()` 回退逻辑

## 定位

部署在注塑机附近的边缘计算服务，负责**实时质量评估和分拣决策**。
目标端到端延迟 <50ms（从收到原始数据到发出分拣命令）。

> 注：Desktop 合并部署模式下，以上逻辑由 `QualityEngine` 在 Desktop 进程内执行，
> 延迟更低（无进程间通信开销）。独立 EdgeAgent 仅在无头部署场景下使用。

## 核心数据流

```
订阅 cycle/raw (模拟器/DAQ发布)
    ↓
CycleProcessor.ProcessCycleMessage()
    |→ 解析原始周期数据
    |→ 参数限值检查
    |→ 型腔压力限值检查
    |→ 传感器故障检测
    |→ 生成 QualityDecision (Good/Suspect/Scrap + 置信度 + 违规列表)
    |→ 生成 SortingCommand (仓位 + 顶出延迟 + 是否需停机)
    ↓
发布 quality/decision (QoS 1)
    ↓
发布 command/sort (QoS 0, 极低延迟)
    ↓
转发 cycle/enriched (原始数据 + 质量决策 → Server)
```

## MQTT 订阅

| 主题 | 处理 |
|------|------|
| `molding/{machineId}/cycle/raw` | 质量判定主流程 |
| `molding/{machineId}/cycle/completed` | 向后兼容旧版模拟器 |
| `edge/{agentId}/config/update` | 配置更新（监控限值等）— TODO待实现 |

## MQTT 发布

| 主题 | QoS | 内容 |
|------|-----|------|
| `molding/{machineId}/quality/decision` | 1 | 质量结果 + 分拣仓位 + 违规列表 + 置信度 + 处理耗时 |
| `molding/{machineId}/command/sort` | 0 | 分拣命令（仓位 + 顶出延迟 + 是否停机） |
| `molding/{machineId}/cycle/enriched` | 1 | 原始数据 + 质量决策封装 → Server |
| `edge/{agentId}/heartbeat` | 0 | 代理心跳（每30秒） |

## 质量判定逻辑（CycleProcessor）

### 参数检查
- 注射压力、保压压力、缓冲量、温度等 vs 配方限值（LSL/USL）
- 超出 → Suspect 或 Scrap（根据偏离程度）

### 型腔压力特征检查
- 峰值压力、填充时间、AUC、浇口冻结时间 vs 型腔限值
- 多穴平衡度检查

### 传感器故障检测
- 信号全零/全恒定 → 传感器断线
- 异常跳变 → 传感器故障

### 输出
- QualityResult: Good / Suspect / Scrap
- ConfidenceScore: 0~1 置信度
- Violations: 违规项列表（参数名、类型、实际值、限值、描述）
- DecisionTime: 判定时间戳

## 分拣命令

| 质量结果 | 分拣仓位 | 说明 |
|---------|---------|------|
| Good | Bin 1 | 合格品 |
| Scrap | Bin 2 | 废品 |
| Suspect | Bin 3 | 可疑品（需复检） |

- EnableAutoSorting 开关控制是否发布分拣命令
- 分拣命令使用 QoS 0（不等 ACK，极低延迟）

## 心跳

- 每 HeartbeatIntervalSeconds（默认30秒）发布一次
- 内容：AgentId、管理的机器列表、运行状态、时间戳
- Server 据此维护边缘代理在线状态

## 配置

- EdgeAgentConfig：AgentId、AssignedMachines、HeartbeatIntervalSeconds、EnableAutoSorting
- 每个代理管理 1~N 台机器
- 支持从 Server 接收配置更新推送（config/update 主题，待实现）
