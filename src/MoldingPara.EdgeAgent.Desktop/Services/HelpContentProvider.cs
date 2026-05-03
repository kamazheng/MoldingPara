using MoldingPara.EdgeAgent.Desktop.Models;

namespace MoldingPara.EdgeAgent.Desktop.Services;

/// <summary>
/// 帮助内容提供者，按标签页索引返回对应的帮助文档。
/// 每个标签页都有两部分内容：
///   1. 使用帮助 —— 介绍软件功能和操作方法
///   2. 专业知识 —— 注塑成型相关的工艺知识
///
/// 内容以结构化对象形式存储，便于维护和国际化扩展。
/// </summary>
public static class HelpContentProvider
{
    /// <summary>所有标签页的帮助内容缓存（延迟初始化）</summary>
    private static readonly Lazy<HelpPage[]> _pages = new(BuildAllPages);

    /// <summary>
    /// 根据标签页索引获取对应的帮助页面。
    /// </summary>
    /// <param name="tabIndex">标签页索引（0=示波器, 1=质量, 2=过程窗口, ...）</param>
    /// <returns>帮助页面对象；索引越界时返回默认页面</returns>
    public static HelpPage GetPage(int tabIndex)
    {
        var pages = _pages.Value;
        return tabIndex >= 0 && tabIndex < pages.Length ? pages[tabIndex] : _defaultPage;
    }

    /// <summary>默认帮助页面（索引无效时使用）</summary>
    private static readonly HelpPage _defaultPage = new()
    {
        TabTitle = "帮助",
        Icon = "?",
        Summary = "选择一个标签页查看对应帮助。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "欢迎使用",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "请从左侧选择一个功能标签页，此处将自动显示对应的帮助文档。" }
                }
            }
        }
    };

    /// <summary>构建所有标签页的帮助内容</summary>
    private static HelpPage[] BuildAllPages() => new[]
    {
        BuildOscilloscopePage(),   // 0: 压力示波器
        BuildQualityPage(),        // 1: 质量看板
        BuildProcessWindowPage(),  // 2: 过程窗口
        BuildRecipePage(),         // 3: 模具配置
        BuildSettingsPage(),       // 4: 设置
        BuildSpcTrendPage(),       // 5: SPC 趋势
        BuildAlarmLogPage(),       // 6: 报警日志
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 0: 压力示波器
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildOscilloscopePage() => new()
    {
        TabTitle = "压力示波器",
        Icon = "~",
        Summary = "实时显示多型腔压力曲线和注射速度曲线，帮助您监控每个注塑周期的成型质量。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "工具栏操作",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("MACHINE", "选择要监控的注塑机（如 IMM-001）"),
                            HelpKeyValue.Of("TIME", "设置X轴时间范围（5~120秒），调整可视窗口"),
                            HelpKeyValue.Of("GRID", "调节网格线密度（1=稀疏，10=密集），根据个人偏好设置"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "建议：将 TIME 设置为略大于一个完整周期时间（通常30~60秒），以便观察完整的压力变化过程。" }
                }
            },
            new HelpSection
            {
                Title = "图表区域",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "图表区域分为多个通道（Channel），每个通道独立显示一组数据：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "C1, C2, C3... — 各型腔的实时压力曲线（Bar），不同型腔用不同颜色区分",
                            "Velocity — 注射速度曲线（mm/s），显示螺杆在各阶段的运动速度",
                            "每条曲线实时滚动更新，无需手动刷新",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "质量指示器",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "右上角显示当前周期的质量判定结果：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("GOOD（绿色）", "所有参数在规格范围内，产品合格"),
                            HelpKeyValue.Of("SUSPECT（橙色）", "参数接近规格边界，需要注意"),
                            HelpKeyValue.Of("SCRAP（红色）", "参数超出规格限，产品废品"),
                            HelpKeyValue.Of("PENDING（灰色）", "等待首次数据到达"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "Cavity KPI 表格",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "图表下方的KPI表格汇总各型腔的关键特征值：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("Peak (Bar)", "型腔压力峰值，反映填充充分程度"),
                            HelpKeyValue.Of("Fill (ms)", "填充时间，从压力上升到达阈值的耗时"),
                            HelpKeyValue.Of("AUC", "曲线下面积（Area Under Curve），综合反映充填能量"),
                            HelpKeyValue.Of("Bal %", "型腔间平衡度百分比，越接近100%越均匀"),
                        }
                    }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "型腔压力曲线基础",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "型腔压力是注塑质量最直接的指标。一条典型的型腔压力曲线包含以下关键阶段：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("填充阶段", "熔体进入型腔，压力快速上升。上升速率反映浇口状态和熔体流动性"),
                            HelpKeyValue.Of("V→P切换", "从速度控制切换到压力控制的转折点，是质量控制的关键时刻"),
                            HelpKeyValue.Of("保压阶段", "维持一定压力补偿冷却收缩，防止缩痕和翘曲"),
                            HelpKeyValue.Of("冷却阶段", "压力逐渐下降，熔体固化定型"),
                            HelpKeyValue.Of("浇口冻结", "浇口处熔体凝固，型腔与流道隔断，压力曲线出现明显拐点"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "曲线异常识别",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "峰值压力偏高 → 可能原因：保压压力设定过高、流道/浇口堵塞、熔体温度过低",
                            "峰值压力偏低 → 可能原因：欠注、漏料、喷嘴/料筒温度不足、螺杆止逆环磨损",
                            "填充时间变长 → 可能原因：熔体温度下降、模具温度变化、浇口磨损",
                            "型腔间不平衡 → 可能原因：流道尺寸不一致、模温不均匀、浇口磨损程度不同",
                            "曲线形状突变 → 可能原因：原料批次变化、设备故障、模具损伤",
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Warning, Text = "当多个型腔的压力曲线形状差异明显增大时，应及时检查模具状态，避免批量不良。" }
                }
            },
            new HelpSection
            {
                Title = "型腔平衡度",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "多型腔模具中，各型腔的填充应尽可能均匀。平衡度（Balance %）通过比较各型腔的峰值压力和AUC来评估。" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "平衡度 > 95% → 优秀，型腔间差异很小",
                            "平衡度 85%~95% → 可接受，建议持续监控",
                            "平衡度 < 85% → 需要关注，可能导致尺寸差异或外观不一致",
                        }
                    }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 1: 质量看板
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildQualityPage() => new()
    {
        TabTitle = "质量看板",
        Icon = "Q",
        Summary = "展示每个工艺参数的实时状态和最近周期的质量判定历史。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "参数卡片",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "页面上方显示所有关键工艺参数的实时状态卡片，每张卡片包含：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "参数名称和当前值（实时更新）",
                            "规格限范围（LSL ~ USL）",
                            "状态指示条：绿色=正常，橙色=警告区，红色=超限",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "最近周期表",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "下方表格展示最近的生产周期记录，包含机台ID、质量判定、各工艺参数值和时间戳。" },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "表格列宽支持拖拽调整，可根据需要扩大特定列的显示宽度。" }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "注塑关键工艺参数",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("注射压力 (Bar)", "螺杆推进熔体所需的液压压力。过高可能导致飞边，过低可能导致欠注。典型范围因材料而异"),
                            HelpKeyValue.Of("保压压力 (Bar)", "V→P切换后维持的压力，用于补偿冷却收缩。通常为注射压力的50%~80%"),
                            HelpKeyValue.Of("缓冲量 (mm)", "注射结束后螺杆前端剩余的熔体量。正常范围5~15mm，过小可能欠注，过大浪费能量"),
                            HelpKeyValue.Of("循环时间 (s)", "一个完整注塑周期的总时间。稳定的循环时间是稳定生产的基础指标"),
                            HelpKeyValue.Of("喷嘴温度 (°C)", "喷嘴加热器的温度。影响熔体流动性和浇口冻结时间"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "质量判定逻辑",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "系统根据以下规则自动判定每个周期的质量：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "Good — 所有参数均在规格限（LSL~USL）范围内",
                            "Suspect — 至少一个参数接近规格边界（处于警告区），产品可能需要加强抽检",
                            "Scrap — 至少一个参数超出规格限，或检测到传感器故障",
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "置信度（Confidence）值越高，表示判定结果越可靠。当参数刚好在边界附近时，置信度会降低。" }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 2: 过程窗口
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildProcessWindowPage() => new()
    {
        TabTitle = "过程窗口",
        Icon = "W",
        Summary = "将当前生产的压力曲线与参考曲线（Golden Curve）进行实时比对，检测过程偏移。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "操作流程",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "1. 选择机台 — 从 MACHINE 下拉框选择要监控的注塑机",
                            "2. 捕获参考曲线 — 在工艺稳定时点击 CAPTURE REF，系统记录当前曲线为标准",
                            "3. 设置容差 — 通过 TOLERANCE 滑条设置允许偏差范围（±1%~±20%）",
                            "4. 实时监控 — 系统自动将后续曲线与参考曲线比对，超出容差时触发报警",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "图表说明",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("绿色带", "参考曲线的容差范围（上下包络线之间）"),
                            HelpKeyValue.Of("蓝色线", "当前周期的实时压力曲线"),
                            HelpKeyValue.Of("红色区域", "曲线超出容差范围的部分"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "偏差日志",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "下方表格记录每个周期的偏差统计：最大偏差、平均偏差和状态（OK/WARN/ALARM）。" },
                    new HelpBlock { Type = HelpBlockType.Warning, Text = "若连续多个周期出现 ALARM 状态，建议立即检查模具和工艺参数。" }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "过程窗口监控原理",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "过程窗口（Process Window）是注塑工业中常用的在线质量监控方法。核心思想是：在工艺稳定时捕获一条「黄金曲线」（Golden Curve），然后将后续每个周期的曲线与之比较。" },
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "与传统的单参数限值检查不同，过程窗口监控整个曲线形状，能够发现更细微的工艺偏移，例如：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "填充速度变化导致的曲线斜率改变",
                            "V→P切换点的微小偏移",
                            "保压阶段的压降速率变化",
                            "浇口冻结时间的漂移",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "容差设置建议",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("±3%~±5%", "精密注塑件（光学/电子连接器），对尺寸精度要求极高"),
                            HelpKeyValue.Of("±5%~±10%", "一般工业件，兼顾灵敏度和误报率"),
                            HelpKeyValue.Of("±10%~±15%", "大型结构件或对过程波动不敏感的产品"),
                            HelpKeyValue.Of("±15%~±20%", "仅用于粗筛，捕捉严重异常"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "建议：初始设置较宽的容差（如±10%），观察一段时间后根据实际报警率逐步收紧。" }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 3: 模具配置
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildRecipePage() => new()
    {
        TabTitle = "模具配置",
        Icon = "R",
        Summary = "管理注塑工艺配置，包括参数限值（LSL/Nominal/USL）的设置、保存和应用。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "配置管理",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "新建配置 — 点击 NEW 按钮，输入配置名称创建新配置",
                            "编辑限值 — 在 PARAMETER LIMITS 表格中直接修改 LSL、Nominal、USL 值",
                            "保存配置 — 点击 SAVE 保存当前修改到配置文件",
                            "删除配置 — 选中配置后点击 DELETE 删除（默认配置不可删除）",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "参数限值说明",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("LSL (Lower Spec Limit)", "规格下限，低于此值判定为废品"),
                            HelpKeyValue.Of("Nominal", "名义值/目标值，工艺应围绕此值波动"),
                            HelpKeyValue.Of("USL (Upper Spec Limit)", "规格上限，高于此值判定为废品"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "配置文件保存在本地 recipes/ 目录下，支持在不同机台间传输共享。" }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "工艺参数设置原则",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "合理的工艺窗口设置是稳定生产的前提。设置规格限时应考虑以下因素：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "根据产品质量要求反推参数范围（从产品到工艺）",
                            "参考材料供应商推荐的加工参数范围",
                            "通过 DOE（实验设计）确定关键参数的最佳值和允许波动范围",
                            "规格限应覆盖正常工艺波动（通常 ±3σ），同时排除不良品对应的参数值",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "连接器注塑要点",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "电子连接器类产品对注塑工艺有以下特殊要求：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "壁厚薄（0.3~1.0mm）→ 需要较高注射速度和压力",
                            "尺寸精度高（±0.02mm）→ 工艺窗口窄，需要精密控制",
                            "多型腔（16~64腔）→ 型腔平衡度直接影响成品率",
                            "嵌件成型常见 → 金属嵌件定位精度影响连接器装配",
                            "材料多为工程塑料（PBT/PA/LCP）→ 加工温度范围窄，对水分敏感",
                        }
                    }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 4: 设置
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildSettingsPage() => new()
    {
        TabTitle = "设置",
        Icon = "S",
        Summary = "配置 MQTT 连接参数和系统运行选项。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "连接设置",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("MQTT Broker", "MQTT消息服务器地址，默认 localhost"),
                            HelpKeyValue.Of("Port", "MQTT服务端口，默认 1883（非加密）"),
                            HelpKeyValue.Of("机台管理", "添加或移除受监控的注塑机ID"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "修改连接地址后需要点击 RECONNECT 重新连接，系统会自动重新订阅所有主题。" }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "MQTT 工业通信",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "MQTT（Message Queuing Telemetry Transport）是工业物联网中广泛使用的轻量级消息协议：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "发布/订阅模式，解耦数据生产者和消费者",
                            "低带宽开销，适合边缘设备和网络受限环境",
                            "支持 QoS（服务质量）等级，确保关键数据不丢失",
                            "主题层级结构（如 molding/IMM-001/cycle/raw）便于数据组织和路由",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "边缘-云架构",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "本系统采用边缘计算架构：注塑机数据由边缘代理（Edge Agent）在本地采集和预处理，只将关键结果上传到中心服务器。" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "边缘端：实时数据采集（1000Hz）、本地质量评估、报警触发",
                            "中心端：历史数据存储、跨机台分析、SPC统计、管理看板",
                            "优势：降低网络依赖、减少延迟、保护生产数据安全",
                        }
                    }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 5: SPC 趋势
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildSpcTrendPage() => new()
    {
        TabTitle = "SPC 趋势",
        Icon = "S",
        Summary = "统计过程控制（SPC）趋势图，含西电规则检测、Cp/Cpk过程能力、可配置的控制参数和报警联动。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "页面说明",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "页面同时显示5个关键工艺参数的趋势图（注射压力、保压压力、缓冲量、循环时间、喷嘴温度），无需切换即可全面掌握工艺状态。" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("蓝色折线", "参数实际值的时间序列"),
                            HelpKeyValue.Of("绿色线", "均值线（Mean），所有样本的平均值"),
                            HelpKeyValue.Of("红色线", "控制限（UCL/LCL），均值 ± Nσ（默认3σ）"),
                            HelpKeyValue.Of("橙色线", "警告限（±2σ），提前预警用"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "标题栏徽章",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "每个参数图表标题行显示多个实时状态徽章：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("σ 徽章", "标准差值。绿色=无越界点，红色=存在越界点"),
                            HelpKeyValue.Of("Cpk 徽章", "过程能力指数。绿色=达标（默认≥1.33），红色=不达标"),
                            HelpKeyValue.Of("违规状态", "「受控」（绿色）或触发的西电规则编号如「R1|R3」（红色）"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "SPC 参数配置",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "点击每个图表右上角的齿轮按钮（⚙），展开该参数的独立配置面板。每个参数可单独配置：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("西电规则开关", "8条规则独立启用/禁用。R1~R3默认开启（最常用），R4~R8默认关闭（特殊场景使用）"),
                            HelpKeyValue.Of("控制限σ", "控制限的标准差倍数，默认3.0。降低到2.0可提高灵敏度但增加误报"),
                            HelpKeyValue.Of("警告限σ", "警告线的标准差倍数，默认2.0。用于提前预警"),
                            HelpKeyValue.Of("窗口大小", "滚动样本窗口保留最近N个数据点（默认30），影响统计精度"),
                            HelpKeyValue.Of("最小样本", "低于此数不计算控制限（默认5），避免样本不足导致误判"),
                            HelpKeyValue.Of("Cpk 目标", "过程能力达标值（默认1.33），低于此值Cpk徽章变红"),
                            HelpKeyValue.Of("报警联动", "启用后违规触发报警，可设置连续违规N次后才触发，减少偶发误报"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "规格限（LSL/USL）从激活的模具配置自动读取，用于计算Cp/Cpk。请确保已在「模具配置」中正确设置规格限。" }
                }
            },
            new HelpSection
            {
                Title = "统计摘要",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "每个图表下方显示实时统计：n（样本数）、x̄（均值）、UCL/LCL（控制限）、OOC（越界点数）。" },
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "SPC 基础概念",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "统计过程控制（SPC）是通过统计方法监控生产过程稳定性的工具。核心思想：过程有两类变异——" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("普通原因变异", "系统固有的随机波动（如材料微小差异、环境温湿度），不可避免也无需干预"),
                            HelpKeyValue.Of("特殊原因变异", "可识别的异常因素（如模具损伤、料批变化、设备故障），需要立即调查和纠正"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "SPC控制图的作用就是区分这两类变异：数据点在控制限内随机波动=过程受控；出现规律性模式=可能存在特殊原因。" }
                }
            },
            new HelpSection
            {
                Title = "西电规则（Western Electric Rules）",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "西电规则是控制图判读的行业标准，定义了8种失控模式。本系统完整实现了全部8条规则：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("R1 — 超3σ", "单点超出控制限。最明显的异常信号，通常意味着突发事件（如材料异物、设备卡顿）"),
                            HelpKeyValue.Of("R2 — 9点同侧", "连续9点在均值同侧。表明过程中心发生了偏移，需要调整参数回中"),
                            HelpKeyValue.Of("R3 — 6点趋势", "连续6点递增或递减。过程正在漂移（如模具磨损、螺杆磨损导致的渐变）"),
                            HelpKeyValue.Of("R4 — 14点交替", "连续14点交替上下。可能是过度调整（操作员频繁微调）或两种物料混合"),
                            HelpKeyValue.Of("R5 — 2/3超2σ", "3个连续点中2个超出2σ。大偏差聚集，虽未超控制限但趋势危险"),
                            HelpKeyValue.Of("R6 — 4/5超1σ", "5个连续点中4个超出1σ。小偏差持续偏离，过程能力正在下降"),
                            HelpKeyValue.Of("R7 — 15点1σ内", "连续15点在1σ范围内。看似稳定实为分层（如测量分辨率不足或数据造假）"),
                            HelpKeyValue.Of("R8 — 8点1σ外", "连续8点在1σ之外。混合分布，可能有两种不同状态交替出现"),
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Tip, Text = "建议：日常监控开启R1~R3即可覆盖80%异常。当需要更高灵敏度时（如新模投产、原料切换），可临时开启R5~R6。R7/R8用于特殊调查场景。" }
                }
            },
            new HelpSection
            {
                Title = "过程能力指数 Cp / Cpk",
                Blocks = new()
                {
                    new HelpBlock { Type = HelpBlockType.Paragraph, Text = "过程能力指数衡量工艺满足规格要求的能力：" },
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("Cp = (USL-LSL) / 6σ", "过程潜力。假设过程完全居中时能否满足规格。Cp≥1.33表示过程散布在规格的75%以内"),
                            HelpKeyValue.Of("Cpk = min((USL-μ)/3σ, (μ-LSL)/3σ)", "实际过程能力。考虑了过程偏心，是更真实的能力度量"),
                        }
                    },
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "Cpk ≥ 2.0 — 六西格玛水平，世界级过程（3.4 PPM）",
                            "Cpk ≥ 1.67 — 精密产品要求（连接器、医疗器械），不良率 < 1 PPM",
                            "Cpk ≥ 1.33 — 一般工业品要求（汽车零部件），不良率 < 63 PPM",
                            "Cpk ≥ 1.0 — 最低可接受水平，不良率 ≈ 2700 PPM",
                            "Cpk < 1.0 — 过程能力不足，需要改进工艺或放宽规格",
                        }
                    },
                    new HelpBlock { Type = HelpBlockType.Warning, Text = "注塑行业通常要求 Cpk ≥ 1.33。Molex 连接器产品建议目标 Cpk ≥ 1.67，关键尺寸应达到 Cpk ≥ 2.0。" }
                }
            },
            new HelpSection
            {
                Title = "SPC 参数调优建议",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("窗口大小", "25~50为常用范围。过小(< 20)统计不稳定，过大(> 100)对变化反应迟钝"),
                            HelpKeyValue.Of("控制限σ倍数", "3σ是行业标准（误报率0.27%）。2σ灵敏度更高但误报率升至4.6%"),
                            HelpKeyValue.Of("报警连续次数", "设为1=立即报警（灵敏但可能频繁），设为2~3=过滤偶发异常（推荐生产环境使用）"),
                        }
                    }
                }
            }
        }
    };

    // ═══════════════════════════════════════════════════════════════════
    //  TAB 6: 报警日志
    // ═══════════════════════════════════════════════════════════════════
    private static HelpPage BuildAlarmLogPage() => new()
    {
        TabTitle = "报警日志",
        Icon = "!",
        Summary = "集中展示所有类型的报警记录，包括质量报警、过程报警和连接报警。",
        UsageHelp = new()
        {
            new HelpSection
            {
                Title = "报警类型",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("Quality", "质量报警 — 周期质量判定为Scrap时触发"),
                            HelpKeyValue.Of("Process", "过程报警 — 压力曲线超出过程窗口容差时触发"),
                            HelpKeyValue.Of("Connection", "连接报警 — MQTT连接断开或恢复时触发"),
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "报警操作",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "Ack（确认）— 勾选表示操作员已知晓该报警并采取了行动",
                            "报警列表按时间倒序排列，最新报警显示在最上方",
                            "分拣门状态指示当前自动分拣的开关状态",
                        }
                    }
                }
            }
        },
        ProfessionalKnowledge = new()
        {
            new HelpSection
            {
                Title = "报警管理最佳实践",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.BulletList,
                        Items = new()
                        {
                            "及时响应 — 报警触发后应在规定时间内确认，并记录处理措施",
                            "根因分析 — 对频繁出现的同类报警进行根本原因分析（如鱼骨图、5WHY）",
                            "避免报警疲劳 — 合理设置报警阈值，减少误报；关键报警应有声光提示",
                            "定期复盘 — 统计报警频次和类型分布，持续优化工艺和设备维护计划",
                        }
                    }
                }
            },
            new HelpSection
            {
                Title = "常见注塑故障与处理",
                Blocks = new()
                {
                    new HelpBlock
                    {
                        Type = HelpBlockType.KeyValue,
                        Pairs = new()
                        {
                            HelpKeyValue.Of("欠注 (Short Shot)", "原因：注射压力/速度不足、熔体温度低、流道堵塞。处理：提高注射参数，检查料温和流道"),
                            HelpKeyValue.Of("飞边 (Flash)", "原因：锁模力不足、注射压力过高、模具磨损。处理：提高锁模力，降低注射/保压压力，检查模具分型面"),
                            HelpKeyValue.Of("缩痕 (Sink Mark)", "原因：保压不足、冷却不均、壁厚差异大。处理：增加保压压力/时间，优化冷却水路"),
                            HelpKeyValue.Of("翘曲 (Warpage)", "原因：冷却不均匀、脱模应力、纤维取向。处理：优化冷却、调整保压、检查脱模"),
                            HelpKeyValue.Of("烧焦 (Burn Mark)", "原因：排气不良、注射速度过快。处理：清洁排气槽，降低末端注射速度"),
                        }
                    }
                }
            }
        }
    };
}
