using Microsoft.EntityFrameworkCore;

namespace MoldingPara.Infrastructure.Persistence;

/// <summary>
/// 待发送消息缓冲记录，存储在本地 SQLite 数据库中。
/// 当 MQTT 连接中断时，边缘代理将待发送消息存入此表，
/// 待连接恢复后按顺序重新发送，确保数据不丢失。
/// </summary>
public class BufferedMessage
{
    /// <summary>数据库自增主键</summary>
    public long Id { get; set; }

    /// <summary>消息的 MQTT 目标主题，例如 "molding/IMM-01/cycle/completed"</summary>
    public string Topic { get; set; } = string.Empty;

    /// <summary>消息正文内容（JSON 字符串），待网络恢复后原样发送</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>MQTT 服务质量等级：0=最多一次，1=至少一次，2=恰好一次，默认为 1</summary>
    public int QosLevel { get; set; } = 1;

    /// <summary>消息创建（入缓冲队列）的时间（UTC），用于排序和超时清理</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>已尝试发送的次数，多次失败后可触发告警或丢弃策略</summary>
    public int RetryCount { get; set; } = 0;

    /// <summary>产生此消息的注塑机编号，用于按机器分组查询和清理</summary>
    public string MachineId { get; set; } = string.Empty;
}

/// <summary>
/// 边缘代理本地 SQLite 数据库上下文（EF Core DbContext）。
/// 用途：
/// 1. 缓存断网时无法上传的 MQTT 消息（PendingMessages 表）
/// 2. 存储型腔压力参考曲线（ReferenceCurves 表，用于形状比对）
/// 3. 存储从服务器下发的监控限值配置（MonitoringLimits 表）
/// 数据库文件默认路径：当前目录下的 edge-buffer.db
/// </summary>
public class LocalBufferDb : DbContext
{
    /// <summary>
    /// 构造函数，由 EF Core 通过 DI 容器注入 DbContextOptions。
    /// </summary>
    public LocalBufferDb(DbContextOptions<LocalBufferDb> options) : base(options) { }

    /// <summary>待发送消息缓冲表，存储断网期间积压的 MQTT 消息</summary>
    public DbSet<BufferedMessage> PendingMessages { get; set; }

    /// <summary>型腔压力参考曲线表，每台机器每个型腔存一条标准曲线</summary>
    public DbSet<ReferenceCurveRecord> ReferenceCurves { get; set; }

    /// <summary>监控限值配置表，存储服务器下发的质量参数上下限</summary>
    public DbSet<MonitoringLimitsRecord> MonitoringLimits { get; set; }

    /// <summary>
    /// 配置数据库表结构和索引，由 EF Core 迁移（Migration）调用。
    /// </summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // 配置 BufferedMessage 表：主键 + 按时间排序索引 + 按机器分组索引
        modelBuilder.Entity<BufferedMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAt);    // 按创建时间索引，用于重发时排序
            e.HasIndex(x => x.MachineId);    // 按机器ID索引，用于按机器清理过期消息
        });

        // 配置 ReferenceCurveRecord 表：主键 + 机器+型腔联合唯一索引（每台机器每个型腔只有一条参考曲线）
        modelBuilder.Entity<ReferenceCurveRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MachineId, x.CavityNumber }).IsUnique(); // 保证唯一性
        });
    }
}

/// <summary>
/// 型腔压力参考曲线数据库记录。
/// 存储某台机器某个型腔的"黄金标准"压力曲线，
/// 新产品的压力曲线与此对比，偏差超出阈值则判为可疑品。
/// 参考曲线通常在生产稳定、产品合格时采集多次取平均生成。
/// </summary>
public class ReferenceCurveRecord
{
    /// <summary>数据库自增主键</summary>
    public long Id { get; set; }

    /// <summary>所属注塑机编号</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>型腔编号（从 1 开始）</summary>
    public int CavityNumber { get; set; }

    /// <summary>参考曲线数据（序列化的 float[] JSON），包含时间-压力对应值</summary>
    public string CurveDataJson { get; set; } = string.Empty; // float[] 的 JSON 序列化

    /// <summary>参考曲线的峰值压力（Bar），用于快速阈值检查，无需反序列化全曲线</summary>
    public double PeakPressureBar { get; set; }

    /// <summary>参考曲线最后更新时间（UTC），定期更新以适应模具磨损等长期变化</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// 监控限值配置数据库记录。
/// 存储从中心服务器下发的质量监控配置（注射压力、模温、缓冲垫量等的上下限）。
/// 边缘代理启动时从本地 SQLite 加载此配置，无需等待服务器连接即可开始质量判定。
/// </summary>
public class MonitoringLimitsRecord
{
    /// <summary>数据库自增主键</summary>
    public long Id { get; set; }

    /// <summary>所属注塑机编号</summary>
    public string MachineId { get; set; } = string.Empty;

    /// <summary>完整的配置 JSON（序列化的 ProcessMonitoringConfig 对象），包含所有参数限值</summary>
    public string ConfigJson { get; set; } = string.Empty; // 完整配置的 JSON 序列化

    /// <summary>配置最后更新时间（UTC），用于判断是否需要从服务器同步最新配置</summary>
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
