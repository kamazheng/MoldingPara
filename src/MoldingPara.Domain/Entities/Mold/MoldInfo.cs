namespace MoldingPara.Domain.Entities.Mold;

/// <summary>
/// 模具信息实体。
/// 存储注塑模具的基本技术资料、维护记录和型腔配置信息。
/// 模具是注塑生产中的核心工装，不同模具（产品）对应不同的工艺参数和质量标准。
/// 系统通过 MoldId 将生产数据、质量决策与特定模具关联，
/// 支持按模具统计良品率、过程能力和模具使用寿命。
/// </summary>
public class MoldInfo
{
    /// <summary>模具唯一标识符，与企业模具台账编号一致，如"MOLD-2023-PA66-001"。
    /// 是生产数据关联的外键，切换模具时更新 InjectionMachine.ActiveMold。</summary>
    public string MoldId { get; set; } = string.Empty;

    /// <summary>模具名称，人类可读的描述，如"汽车进气管接头模具-8腔"，显示在HMI看板上。</summary>
    public string MoldName { get; set; } = string.Empty;

    /// <summary>零件料号（Part Number），如"PN-12345-A"，对应客户图纸和质量标准。</summary>
    public string PartNumber { get; set; } = string.Empty;

    /// <summary>零件功能描述，如"发动机进气歧管连接件"，帮助操作员快速了解产品用途。</summary>
    public string PartDescription { get; set; } = string.Empty;

    /// <summary>模具总型腔数量，单穴模为1，多穴模可为2/4/8/16/32等。
    /// 决定每个注塑周期可产出的零件数量。</summary>
    public int CavityCount { get; set; }

    /// <summary>模具累计注塑次数（总模次/总周期数），从模具投产开始累计。
    /// 用于判断模具是否接近维护周期。超过 MaintenanceIntervalShots 时触发保养提醒。</summary>
    public int LifetimeShotCount { get; set; }

    /// <summary>模具保养间隔模次，默认50万模次。
    /// 达到此模次时系统提醒安排预防性维护（检查型腔磨损、清洁冷却水路、润滑导柱）。</summary>
    public int MaintenanceIntervalShots { get; set; } = 500000;

    /// <summary>最近一次保养完成的日期（UTC）。结合 LifetimeShotCount 判断距上次保养已使用多少模次。</summary>
    public DateTimeOffset LastMaintenanceDate { get; set; }

    /// <summary>模具适用的原材料名称，如"PP"（聚丙烯）、"ABS"、"PA66"（尼龙66）、"PC"（聚碳酸酯）。
    /// 原材料不同，工艺参数（温度、压力、冷却时间）差异显著，使用此字段防止错误装料生产。</summary>
    public string Material { get; set; } = string.Empty; // PP, ABS, PA66, PC...

    /// <summary>各型腔的传感器规格和校准配置列表，与 CavityCount 数量对应（每腔一个CavitySpec）。
    /// 边缘代理读取此列表初始化压力采集通道的校准参数。</summary>
    public List<CavitySpec> CavitySpecs { get; set; } = new();

    /// <summary>模具信息在系统中的创建时间（UTC），即模具首次录入系统的时间。</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
