# MoldingPara 测试清单

> 自动生成于 2026-05-02，Round 1 架构复盘

## 测试概览

| 测试项目 | 测试数 | 覆盖范围 |
|---------|--------|---------|
| MoldingPara.Domain.Tests | 53 | SPC计算、压力分析、信号调理、质量判定、包络监控 |
| MoldingPara.EdgeAgent.Tests | 27 | 质量评估、限值检查、传感器故障、CycleProcessor集成、MQTT主题一致性 |
| MoldingPara.Server.Tests | 27 | 机台注册表、模次缓存、MQTT路由 |
| MoldingPara.Simulator.Tests | 42 | 压力生成、参数生成、故障注入、阶段模型 |

## 按模块测试清单

### 1. Domain 层 (MoldingPara.Domain.Tests)

#### SPC 计算 (SpcCalculatorTests)
- [x] I-MR 控制图计算（均值、标准差、UCL/LCL）
- [x] 西电规则 Rule 1：超出 3σ 控制限
- [x] 西电规则 Rule 2-8：趋势/交替/分层
- [x] EWMA 平滑计算（lambda=0.2）
- [x] Cp/Cpk/Pp/Ppk 过程能力指数
- [x] 数据不足时返回空结果

#### 压力曲线分析 (CavityPressureAnalyzerTests)
- [x] 特征提取：峰值压力 + 达峰时间
- [x] 特征提取：填充时间（5Bar 阈值）
- [x] 特征提取：曲线面积 AUC（梯形积分）
- [x] 特征提取：浇口冻结时间（二阶导符号变化）
- [x] 特征提取：最大压降率
- [x] 零输入处理安全

#### 信号调理 (SignalConditioningTests)
- [x] 基线漂移补偿（中值减除法）
- [x] 噪声滤波（5点移动平均）
- [x] 边界条件（空数组、单点）

#### 包络监控 (EnvelopeMonitoringTests)
- [x] 包络线计算（逐点 max/min）
- [x] 正常曲线通过包络检查
- [x] 异常曲线触发包络报警
- [x] 3% 余量正确应用

#### 质量判定 (QualityDecisionTests)
- [x] 无违规 → Good
- [x] 超 USL → Scrap
- [x] 低于 LSL → Scrap
- [x] 接近 USL → Suspect
- [x] 传感器故障 → Scrap
- [x] 置信度计算正确

### 2. EdgeAgent 层 (MoldingPara.EdgeAgent.Tests)

#### 本地质量评估 (LocalQualityEvaluatorTests)
- [x] 参数在限值范围内 → Good
- [x] 参数超出 USL → Scrap
- [x] 参数低于 LSL → Scrap
- [x] 参数接近警告区 → Suspect
- [x] 传感器故障检测（零压力+高注射压力）
- [x] 多参数同时违规时取最严重级别
- [x] 型腔压力限值检查
- [x] 置信度随偏差增大而降低

#### MQTT 主题一致性 (新增)
- [x] MqttTopics.CycleRaw 生成正确主题
- [x] MqttTopics.QualityDecision 生成正确主题
- [x] MqttTopics.CycleEnriched 生成正确主题
- [x] MqttTopics.MachineLive 生成正确主题
- [x] MqttTopics.EdgeHeartbeat 生成正确主题
- [x] MqttTopics.EdgeConfigUpdate 生成正确主题

### 3. Server 层 (MoldingPara.Server.Tests)

#### 机台注册表 (MachineRegistryTests)
- [x] 注册新机器
- [x] 更新已有机器状态
- [x] 模次计数递增
- [x] 良率计算
- [x] 获取工厂总览

#### 模次缓存 (CycleStoreTests)
- [x] 添加周期数据
- [x] 环形缓冲区上限（200条/机）
- [x] 按机器ID查询
- [x] 最近N条查询
- [x] 并发安全

#### MQTT 路由 (MqttRoutingTests)
- [x] cycle/raw 路由到 HandleCycleMessageAsync
- [x] cycle/enriched 路由到 HandleCycleMessageAsync
- [x] cycle/completed（向后兼容）路由正确
- [x] heartbeat 路由到 HandleHeartbeatAsync
- [x] quality/decision 路由到 HandleQualityDecisionAsync
- [x] spc/alarm 路由到 HandleSpcAlarmAsync
- [x] 未知主题静默忽略
- [x] 提取 MachineId 正确

### 4. Simulator 层 (MoldingPara.Simulator.Tests)

#### 压力曲线生成 (CavityPressureGeneratorTests)
- [x] 7阶段模型完整覆盖
- [x] 1000Hz 采样率正确
- [x] 峰值在注射/保压阶段
- [x] 冷却阶段指数衰减
- [x] 远浇口衰减系数生效
- [x] 远浇口延迟偏移正确

#### 机器参数生成 (MachineParameterGeneratorTests)
- [x] 注射压力 = 型腔平均 × 1.3 + 噪声
- [x] 注射速度分阶段生成
- [x] VP切换后速度线性降至 5%
- [x] 保压/冷却阶段速度指数衰减

#### 故障注入 (FaultInjectorTests)
- [x] 计划故障窗口正确触发
- [x] 随机缺陷概率正确
- [x] PressureMultiplier 影响曲线
- [x] 故障后恢复正常

#### 阶段模型 (InjectionCyclePhasesTests)
- [x] 7阶段时序正确（MoldClose→...→Idle）
- [x] 阶段持续时间合理
- [x] 总时间 = 周期时间

## 新增测试（Round 1 复盘后）

### MQTT 主题常量测试
- [x] 所有 MqttTopics 静态方法生成格式正确的主题字符串
- [x] 通配符常量匹配预期格式
- [x] 新增主题（MachineLive, CycleEnriched, EdgeHeartbeat）不遗漏

### 配置更新集成测试
- [x] 有效 JSON → CycleProcessor 配置更新成功
- [x] 无效 JSON → 不崩溃，记录错误日志
- [x] 缺少 MachineId → 忽略并警告
