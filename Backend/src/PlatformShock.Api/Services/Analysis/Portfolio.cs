using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>
/// Ảnh chụp dữ liệu của một doanh nghiệp tại thời điểm phân tích:
/// danh mục SKU + biểu phí 3 sàn + văn bản chính sách + tên ngành.
/// Mọi bộ phân tích (Impact, Simulator, Allocator...) là hàm thuần trên Portfolio
/// → dễ kiểm thử và không phụ thuộc DB.
/// </summary>
public sealed record Portfolio(
    IReadOnlyList<Sku> Skus,
    IReadOnlyDictionary<string, PlatformPolicy> Policies,
    IReadOnlyList<PolicyDoc> Docs,
    IReadOnlyDictionary<string, string> IndustryNames)
{
    public PlatformPolicy Policy(string platform) => Policies[platform];
    public bool HasChange(string platform) => Policies[platform].Next is not null;
    public Sku? FindSku(string code) => Skus.FirstOrDefault(s => s.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
    public string IndustryName(string code) => IndustryNames.TryGetValue(code, out var n) ? n : code;

    /// <summary>Đọc toàn bộ dữ liệu cần phân tích của một doanh nghiệp (read-only).</summary>
    public static async Task<Portfolio> LoadAsync(AppDbContext db, int companyId)
    {
        var skus = await db.Skus.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Id).ToListAsync();
        var pols = await db.PlatformPolicies.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Platform);
        var docs = await db.PolicyDocs.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Id).ToListAsync();
        var inds = await db.Industries.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Code, x => x.Name);
        return new Portfolio(skus, pols, docs, inds);
    }
}
