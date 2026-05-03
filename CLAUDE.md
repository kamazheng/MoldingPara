# CLAUDE.md — MoldingPara 项目开发规范

## 代码注释要求（全局强制）

所有代码文件必须添加**完整的中文注释**，要求小白都能看懂：

- 每个类/接口：添加 `<summary>` 说明其用途、在系统中的角色
- 每个公共方法：添加 `<summary>` 说明功能、参数含义、返回值
- 关键私有方法：添加注释说明业务逻辑
- 重要字段/属性：行尾注释说明用途和单位（如"压力(Bar)"、"时间(ms)"）
- 复杂算法段落：添加分步注释解释每一步的目的
- 注释语言：**中文**

## 技术栈

- .NET 10, Avalonia 11, LiveChartsCore 2.0-rc4, MQTTnet 4.3.7
- CommunityToolkit.Mvvm（[ObservableProperty]、[RelayCommand]）
- SkiaSharp 用于图表渲染
- xUnit + Moq 用于单元测试

## 项目结构

- `src/MoldingPara.Simulator` — 注塑机硬件模拟器
- `src/MoldingPara.EdgeAgent.Desktop` — Avalonia 桌面HMI
- `src/MoldingPara.EdgeAgent` — 边缘代理服务
- `src/MoldingPara.Domain` — 领域层
- `src/MoldingPara.Server` — Blazor Server 中心看板
- `src/MoldingPara.Shared` — 共享消息/DTO
- `src/MoldingPara.Infrastructure` — 基础设施

## 设计文档维护规则（全局强制）

每次需求变更或新功能完成后，**必须同步更新相关设计文档**：

- `docs/ARCHITECTURE.md` — 系统架构、MQTT主题契约、数据流、领域模型
- `docs/HMI-DESIGN.md` — 桌面HMI各功能模块设计要求
- `docs/SIMULATOR-DESIGN.md` — 模拟器设计要求
- `docs/EDGE-AGENT-DESIGN.md` — 边缘代理设计要求

更新要求：
1. 每次总结用户提出的最新需求时，整理并更新到对应设计文档
2. 设计文档记录的是"要求"和"规约"，不是实现细节
3. 防止上下文丢失：设计文档是跨会话的需求真相来源
4. 不要在 CLAUDE.md 中堆积具体设计要求，只放通用开发规范

## 通用设计原则

- **布局紧凑**：一屏显示尽量多信息，小字号，小间距，高信息密度
- **实时性**：MQTT数据到达 → 图表增量更新，不重建
- **防闪烁**：固定坐标轴比例 + 稳定Series对象 + 禁用动画 + ObservableCollection
- **对标工业标准**：参考 Kistler CoMo / RJG eDart
- **关注点分离**：数据采集与质量决策解耦
