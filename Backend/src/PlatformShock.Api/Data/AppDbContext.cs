using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Data;

/// <summary>
/// EF Core DbContext (SQLite). Các kiểu phức tạp (Dictionary, FeeSet) được lưu
/// dưới dạng cột JSON để giữ schema gọn.
/// </summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Industry> Industries => Set<Industry>();
    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<CategoryFee> CategoryFees => Set<CategoryFee>();
    public DbSet<PricingEntry> PricingEntries => Set<PricingEntry>();
    public DbSet<AdminPolicy> AdminPolicies => Set<AdminPolicy>();
    public DbSet<SupportRequest> SupportRequests => Set<SupportRequest>();
    public DbSet<AdminLog> AdminLogs => Set<AdminLog>();
    public DbSet<ShopSku> ShopSkus => Set<ShopSku>();
    public DbSet<Sku> Skus => Set<Sku>();
    public DbSet<PlatformPolicy> PlatformPolicies => Set<PlatformPolicy>();
    public DbSet<PolicyDoc> PolicyDocs => Set<PolicyDoc>();
    public DbSet<RecommendationDecision> Decisions => Set<RecommendationDecision>();
    public DbSet<CustomRecommendation> CustomRecommendations => Set<CustomRecommendation>();
    public DbSet<AlertRead> AlertReads => Set<AlertRead>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<ActivityLog> Activities => Set<ActivityLog>();
    public DbSet<MonthlyStat> MonthlyStats => Set<MonthlyStat>();
    public DbSet<TrackingPoint> TrackingPoints => Set<TrackingPoint>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(x => x.Email).IsUnique();
        b.Entity<Industry>().HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        b.Entity<Sku>().HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        b.Entity<PlatformPolicy>().HasIndex(x => new { x.CompanyId, x.Platform }).IsUnique();
        b.Entity<PolicyDoc>().HasIndex(x => new { x.CompanyId, x.Code }).IsUnique();
        b.Entity<RecommendationDecision>().HasIndex(x => new { x.CompanyId, x.RecommendationId }).IsUnique();
        b.Entity<AlertRead>().HasIndex(x => new { x.CompanyId, x.AlertId }).IsUnique();

        b.Entity<Shop>().HasIndex(x => new { x.CompanyId, x.Platform, x.Seq }).IsUnique();
        b.Entity<Shop>().Property(x => x.Industries).HasJsonConversion();
        b.Entity<ShopSku>().HasIndex(x => new { x.ShopId, x.SkuCode }).IsUnique();
        b.Entity<PricingEntry>().HasIndex(x => new { x.ShopId, x.SkuCode, x.Which }).IsUnique();
        b.Entity<ShopSku>().HasIndex(x => new { x.CompanyId, x.SkuCode });
        b.Entity<Sku>().Property(x => x.Sold).HasJsonConversion();
        b.Entity<PlatformPolicy>().Property(x => x.Current).HasJsonConversion();
        b.Entity<PlatformPolicy>().Property(x => x.Next).HasJsonConversion();
    }
}

internal static class JsonColumnExtensions
{
    /// <summary>
    /// Lưu property dạng JSON. Comparer so sánh theo chuỗi JSON nên EF phát hiện được
    /// thay đổi kể cả khi sửa trực tiếp bên trong Dictionary.
    /// </summary>
    public static PropertyBuilder<T> HasJsonConversion<T>(this PropertyBuilder<T> p)
    {
        p.HasConversion(new ValueConverter<T, string>(v => Ser(v), s => Des<T>(s)),
            new ValueComparer<T>((a, c) => Ser(a) == Ser(c), v => Ser(v).GetHashCode(), v => Des<T>(Ser(v))));
        return p;
    }

    public static string Ser<T>(T v) => JsonSerializer.Serialize(v);
    public static T Des<T>(string s) => JsonSerializer.Deserialize<T>(s)!;
}
