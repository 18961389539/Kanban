using Kanban.Collector.Core.Entities;
using Kanban.Collector.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace Kanban.Collector.Core.Data;

/// <summary>
/// 质量体系数据库上下文（独立数据库文件 quality.db）：质量检验单 / 检验项 / 测量值 / 不良处置单。
/// 全新数据库走 EnsureCreated（与 sn_events.db 同模式，不参与 EF 迁移）；
/// 将来加列走 DatabaseProvider 的幂等补列或迁移流程。
/// </summary>
public class QualityDbContext : KanbanDbContextBase
{
    public DbSet<QualityInspection> Inspections => Set<QualityInspection>();
    public DbSet<QualityInspectionItem> InspectionItems => Set<QualityInspectionItem>();
    public DbSet<QualityMeasurement> Measurements => Set<QualityMeasurement>();
    public DbSet<NonconformanceRecord> Nonconformances => Set<NonconformanceRecord>();

    public QualityDbContext(AppSettings appSettings) : base(appSettings, "quality.db") { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QualityInspection>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.InspectionNo).IsUnique();
            e.HasIndex(x => new { x.DeviceId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Status);
            e.Property(x => x.Type).HasConversion<int>();
            e.Property(x => x.Status).HasConversion<int>();
            e.Property(x => x.Result).HasConversion<int>();
            e.Property(x => x.InspectionNo).IsRequired().HasMaxLength(64);
            e.Property(x => x.DeviceId).IsRequired().HasMaxLength(64);
            e.Property(x => x.DeviceName).HasMaxLength(128);
            e.Property(x => x.ProductCode).HasMaxLength(64);
            e.Property(x => x.BatchNo).HasMaxLength(64);
            e.Property(x => x.Sn).HasMaxLength(128);
            e.Property(x => x.Inspector).HasMaxLength(64);
            e.Property(x => x.Remark).HasMaxLength(512);

            e.HasMany(x => x.Items)
                .WithOne()
                .HasForeignKey(x => x.InspectionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QualityInspectionItem>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.InspectionId);
            e.Property(x => x.Result).HasConversion<int>();
            e.Property(x => x.ItemName).IsRequired().HasMaxLength(128);
            e.Property(x => x.Unit).HasMaxLength(32);
            e.Property(x => x.Remark).HasMaxLength(512);

            e.HasMany(x => x.Measurements)
                .WithOne()
                .HasForeignKey(x => x.ItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QualityMeasurement>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.ItemId);
            e.HasIndex(x => x.InspectionId);
        });

        modelBuilder.Entity<NonconformanceRecord>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.NcrNo).IsUnique();
            e.HasIndex(x => new { x.DeviceId, x.CreatedAt });
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.InspectionId);
            e.Property(x => x.Severity).HasConversion<int>();
            e.Property(x => x.Disposition).HasConversion<int>();
            e.Property(x => x.Status).HasConversion<int>();
            e.Property(x => x.NcrNo).IsRequired().HasMaxLength(64);
            e.Property(x => x.DeviceId).IsRequired().HasMaxLength(64);
            e.Property(x => x.DeviceName).HasMaxLength(128);
            e.Property(x => x.Sn).HasMaxLength(128);
            e.Property(x => x.BatchNo).HasMaxLength(64);
            e.Property(x => x.ProductCode).HasMaxLength(64);
            e.Property(x => x.ItemName).HasMaxLength(128);
            e.Property(x => x.DefectName).IsRequired().HasMaxLength(128);
            e.Property(x => x.Description).HasMaxLength(512);
            e.Property(x => x.Owner).HasMaxLength(64);
            e.Property(x => x.RootCause).HasMaxLength(512);
            e.Property(x => x.Action).HasMaxLength(512);
            e.Property(x => x.CreatedBy).HasMaxLength(64);
        });
    }
}
