namespace MoldingPara.EdgeAgent.Desktop.Models;

/// <summary>
/// 单个工艺参数的上下限规格定义。
/// 在SPC和质量评估中，每个被监控的参数都需要一个合格范围：
///   LSL（下规格限）~ Nominal（标称值）~ USL（上规格限）
/// 超出此范围的数据点将被标记为异常。
/// </summary>
public class ParameterLimit
{
    /// <summary>参数名称（中文），例如"注射压力"、"缓冲量"，用于界面显示和数据匹配。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>参数单位，例如 "Bar"、"mm"、"s"、"°C"，纯粹用于界面显示，不参与计算。</summary>
    public string Unit { get; set; } = string.Empty;

    /// <summary>下规格限（Lower Specification Limit）。参数值低于此值时判定为不合格。</summary>
    public double Lsl { get; set; }

    /// <summary>参数标称值（目标值）。工艺调试时以此为中心进行优化，也是SPC中心线参考。</summary>
    public double Nominal { get; set; }

    /// <summary>上规格限（Upper Specification Limit）。参数值高于此值时判定为不合格。</summary>
    public double Usl { get; set; }
}

/// <summary>
/// 注塑模具的工艺配方（Recipe），包含模具基本信息和一组工艺参数的规格限。
/// 一套配方对应一套模具+材料的组合，切换产品时需切换配方。
/// 配方列表持久化保存在用户目录下的 ~/.moldingpara/recipes.json 文件中。
/// 同一时刻只有一个配方处于激活状态（IsActive = true），激活配方的参数限用于实时质量评估。
/// </summary>
public class MoldRecipe
{
    /// <summary>配方唯一标识符（GUID字符串），自动生成，用于持久化存储和跨系统引用。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>配方名称（用户自定义），例如"手机壳-PA66-8腔"，在下拉列表中显示。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>模具编号，与车间物理模具的编号对应，便于追溯和防呆。</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>原材料牌号，例如"PA66-GF30"，记录在案方便换料时检查兼容性。</summary>
    public string Material { get; set; } = string.Empty;

    /// <summary>模腔数量（默认1腔）。影响压力曲线解析时需要处理的模腔特征记录数量。</summary>
    public int CavityCount { get; set; } = 1;

    /// <summary>
    /// 是否为当前激活配方。激活配方的参数限会被质量评估管线读取并用于判定合格/废品。
    /// 同一时刻同一台机器只允许一个配方为 true。
    /// </summary>
    public bool IsActive { get; set; }

    /// <summary>
    /// 此配方归属的机台编号（如"IMM-001"）。
    /// 不同机台可以有各自独立的激活配方，空字符串表示通用配方（适用于所有机台）。
    /// </summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>
    /// 本配方包含的所有工艺参数规格限列表。
    /// 每一项对应一个被监控的参数（如注射压力、保压压力、缓冲量等），
    /// 列表在界面上以表格形式展示供操作员编辑。
    /// </summary>
    public List<ParameterLimit> ParameterLimits { get; set; } = new();

    /// <summary>
    /// 创建一个带有默认工艺参数限的示例配方，方便新用户快速上手。
    /// 默认参数值基于典型注塑工艺经验值设置，实际使用时需根据具体产品和模具调整。
    /// </summary>
    /// <param name="name">配方名称，默认为"新配方"。</param>
    /// <param name="machineId">归属机台编号，空字符串表示通用配方。</param>
    /// <returns>包含5个默认参数限的 MoldRecipe 实例。</returns>
    public static MoldRecipe CreateDefault(string name = "新配方", string machineId = "")
    {
        return new MoldRecipe
        {
            Name = name,
            MachineId = machineId,
            ParameterLimits = new List<ParameterLimit>
            {
                // 注射压力典型范围：800~1200 Bar，标称 1000 Bar
                new() { Name = "注射压力", Unit = "Bar", Lsl = 800, Nominal = 1000, Usl = 1200 },
                // 保压压力典型范围：500~800 Bar，标称 650 Bar
                new() { Name = "保压压力", Unit = "Bar", Lsl = 500, Nominal = 650, Usl = 800 },
                // 缓冲量典型范围：3~8 mm，标称 5 mm
                new() { Name = "缓冲量",   Unit = "mm",  Lsl = 3,   Nominal = 5,   Usl = 8   },
                // 循环时间典型范围：18~28 s，标称 22 s
                new() { Name = "循环时间", Unit = "s",   Lsl = 18,  Nominal = 22,  Usl = 28  },
                // 喷嘴温度典型范围：230~300 °C，标称 260 °C
                new() { Name = "喷嘴温度", Unit = "°C",  Lsl = 230, Nominal = 260, Usl = 300  },
            }
        };
    }
}
