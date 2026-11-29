using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Thư viện chính sách (Policy Hub): biết chính sách hiện tại của các sàn, chính sách nào đang / sắp thay đổi
/// ảnh hưởng tới SKU đang kinh doanh, và so sánh giữa các sàn theo 3 nhóm: phí chung, phí dịch vụ, phí riêng ngành hàng.
/// Phí theo ngành rất chi tiết (tới danh mục cấp 3) nên lưu thành bảng tra cứu (CategoryFee) + tìm kiếm,
/// chỉ làm nổi bật danh mục khớp với ngành hàng doanh nghiệp đang bán.
/// </summary>
public static class LibraryEndpoints
{
    /// <summary>Thuế khấu trừ tại nguồn của hộ kinh doanh/cá nhân trên sàn: 1% GTGT + 0,5% TNCN.</summary>
    public const double WithholdingTax = 0.015;

    public static void MapLibraryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/library").WithTags("Library").RequireAuthorization();

        // Tra cứu phí theo danh mục: lọc sàn, loại shop, cấp, trạng thái, từ khóa (mã hoặc tên); mine = chỉ danh mục của tôi
        g.MapGet("/categories", async (string? q, string? platform, string? shopType, int? level, string? status, bool? mine, ClaimsPrincipal u, AppDbContext db) =>
        {
            var myCats = await MyCategories(db, u.CompanyId());
            var rows = await db.CategoryFees.AsNoTracking().ToListAsync();
            var term = q?.Trim().ToLowerInvariant();
            var list = rows
                .Where(r => !Platforms.IsValid(platform) || r.Platform == platform)
                .Where(r => string.IsNullOrEmpty(shopType) || r.ShopType == shopType)
                .Where(r => level is null || r.Level == level)
                .Where(r => string.IsNullOrEmpty(status) || r.Status == status)
                .Where(r => string.IsNullOrEmpty(term) || (r.Code + " " + r.Path + " " + r.Level1).ToLowerInvariant().Contains(term))
                .Where(r => mine != true || myCats.Contains(r.Level1))
                .OrderBy(r => r.Level1).ThenBy(r => r.Level).ThenBy(r => r.Path).ThenBy(r => Array.IndexOf(Platforms.All, r.Platform)).ThenBy(r => r.ShopType)
                .Take(500)
                .Select(r => new { r.Id, r.Platform, r.ShopType, r.Code, r.Level, r.Level1, r.Path, r.MinRate, r.MaxRate, r.Effective, r.Status, r.Note, mine = myCats.Contains(r.Level1) });
            return Results.Ok(list);
        });

        g.MapGet("/overview", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var pf = await Portfolio.LoadAsync(db, cid);
            var company = await db.Companies.Include(c => c.Industries).Include(c => c.Shops).AsNoTracking().FirstAsync(c => c.Id == cid);
            var fees = await db.CategoryFees.AsNoTracking().ToListAsync();
            var myCats = company.Industries.Select(i => i.Category).Where(c => c.Length > 0).ToHashSet();
            var today = DateOnly.FromDateTime(DateTime.Today);

            // ---- Bảng phí cố định theo danh mục cấp 1 × 6 cột (Shopee / Shopee Mall / TikTok / TikTok Mall / Lazada / LazMall) ----
            var columns = Platforms.All.SelectMany(p => new[] { ShopTypes.Normal, ShopTypes.Mall }.Select(t => new { platform = p, shopType = t,
                label = (p, t) switch { (Platforms.Shopee, ShopTypes.Mall) => "Shopee Mall", (Platforms.TikTok, ShopTypes.Mall) => "TikTok Mall", (Platforms.Lazada, ShopTypes.Mall) => "LazMall", _ => Platforms.Names[p] } })).ToList();
            var matrix = Categories.Level1.Select(cat => new
            {
                category = cat, mine = myCats.Contains(cat),
                cells = columns.Select(col =>
                {
                    var cur = fees.FirstOrDefault(f => f.Level == 1 && f.Level1 == cat && f.Platform == col.platform && f.ShopType == col.shopType && f.Status == "current");
                    var nxt = fees.FirstOrDefault(f => f.Level == 1 && f.Level1 == cat && f.Platform == col.platform && f.ShopType == col.shopType && f.Status == "upcoming");
                    return new { min = cur?.MinRate, max = cur?.MaxRate, nextMin = nxt?.MinRate, nextMax = nxt?.MaxRate, nextEffective = nxt?.Effective };
                }),
            });

            // ---- Nhóm phí: phí chung (bắt buộc, theo đơn), phí dịch vụ (không bắt buộc), phí riêng ngành hàng (bắt buộc) ----
            object Cell(string p, Func<FeeSet, double> sel, string unit)
            {
                var pol = pf.Policy(p);
                var c = sel(pol.Current); var n = pol.Next is null ? c : sel(pol.Next);
                return new { platform = p, current = c, next = n, changed = Math.Abs(c - n) > 1e-9, unit, effective = n != c ? pol.Effective : null };
            }
            object Text(string p, string text) => new { platform = p, text };
            var general = new[]
            {
                new { name = "Phí thanh toán / xử lý giao dịch", note = "% trên giá trị đơn – mọi đơn phát sinh", cells = Platforms.All.Select(p => Cell(p, f => f.Payment, "%")).ToList() },
                new { name = "Phí cố định theo đơn (hạ tầng / xử lý đơn)", note = "đồng / đơn", cells = Platforms.All.Select(p => Cell(p, f => f.Fixed, "đ")).ToList() },
                new { name = "Thuế khấu trừ (hộ kinh doanh / cá nhân)", note = "1% GTGT + 0,5% TNCN do sàn khấu trừ", cells = Platforms.All.Select(p => (object)new { platform = p, current = WithholdingTax, next = WithholdingTax, changed = false, unit = "%" }).ToList() },
            };
            var service = new[]
            {
                new { name = "Phí dịch vụ & chương trình", note = "Gói dịch vụ / chương trình người bán tham gia", cells = Platforms.All.Select(p => Cell(p, f => f.Service, "%")).ToList() },
                new { name = "Gói vận chuyển / voucher (Freeship, Voucher Xtra…)", note = "Tùy chọn tham gia", cells = Platforms.All.Select(p => Text(p, pf.Policy(p).Shipping)).ToList() },
                new { name = "Khuyến mãi (Flash Sale, Mega Sale…)", note = "Điều kiện tham gia chương trình", cells = Platforms.All.Select(p => Text(p, pf.Policy(p).Promo)).ToList() },
                new { name = "Tiếp thị liên kết (Affiliate / KOC)", note = "% hoa hồng do người bán tự đặt theo chiến dịch", cells = Platforms.All.Select(p => Text(p, "Tùy chiến dịch (thường 0–20%)")).ToList() },
                new { name = "Quảng cáo (Ads)", note = "Chi phí theo ngân sách người bán", cells = Platforms.All.Select(p => Text(p, pf.Policy(p).AdsInfo)).ToList() },
            };
            var byIndustry = company.Industries.OrderBy(i => i.Code).Select(i => new
            {
                name = $"{i.Name} ({i.Code})", note = i.Category,
                cells = Platforms.All.Select(p =>
                {
                    var pol = pf.Policy(p);
                    var c = pol.Current.CommissionFor(i.Code); var n = pol.Next?.CommissionFor(i.Code) ?? c;
                    var refRow = fees.FirstOrDefault(f => f.Level == 1 && f.Level1 == i.Category && f.Platform == p && f.ShopType == ShopTypes.Normal && f.Status == "current");
                    return (object)new { platform = p, current = c, next = n, changed = Math.Abs(c - n) > 1e-9, unit = "%", effective = c != n ? pol.Effective : null,
                        refMin = refRow?.MinRate, refMax = refRow?.MaxRate };
                }).ToList(),
            }).ToList();

            // ---- Thay đổi chính sách & ảnh hưởng tới SKU đang kinh doanh ----
            int Affected(string platform, string? industry, string? category = null) => pf.Skus.Count(s =>
                s.SoldOn(platform) > 0 &&
                (industry is null || s.Industry == industry) &&
                (category is null || company.Industries.Any(i => i.Code == s.Industry && i.Category == category)));
            var docChanges = pf.Docs.Where(d => d.Status != PolicyStatus.Expired).Select(d => new
            {
                kind = "policy", d.Platform, d.Title, d.Group, d.Change, d.Effective, d.Status,
                daysLeft = d.Effective is { } e && e > today ? e.DayNumber - today.DayNumber : (int?)null,
                affectedSkus = Affected(d.Platform, d.Industry),
                d.SourceUrl,
            });
            var catChanges = fees.Where(f => f.Status == "upcoming").Select(f =>
            {
                var cur = fees.FirstOrDefault(x => x.Status == "current" && x.Platform == f.Platform && x.ShopType == f.ShopType && x.Code == f.Code && x.Level == f.Level);
                var shopTypeOk = company.Shops.Any(s => s.Platform == f.Platform && s.Type == f.ShopType);
                return new
                {
                    kind = "category", f.Platform,
                    Title = $"Phí cố định {f.Path}{(f.ShopType == ShopTypes.Mall ? " (Mall)" : "")}",
                    Group = PolicyGroups.Commission,
                    Change = cur is null ? $"{Fmt.Pct(f.MaxRate)}" : $"{RangeText(cur)} → {RangeText(f)}",
                    f.Effective, Status = PolicyStatus.Upcoming,
                    daysLeft = f.Effective is { } e && e > today ? e.DayNumber - today.DayNumber : (int?)null,
                    affectedSkus = shopTypeOk ? Affected(f.Platform, null, f.Level1) : 0,
                    SourceUrl = (string?)SeedData.OfficialSource(f.Platform),
                };
            });
            var changes = docChanges.Concat(catChanges)
                .OrderBy(x => x.Status == PolicyStatus.Upcoming ? 0 : 1).ThenBy(x => x.Effective).ToList();

            return Results.Ok(new
            {
                note = CategoryFeeSeed.SourceNote,
                myCategories = myCats,
                columns, matrix,
                groups = new object[]
                {
                    new { key = "general", label = "Phí chung khi đơn hàng phát sinh", mandatory = true, rows = general },
                    new { key = "category", label = "Phí riêng theo ngành hàng / SKU", mandatory = true, rows = byIndustry },
                    new { key = "service", label = "Phí dịch vụ (không bắt buộc)", mandatory = false, rows = service },
                },
                changes,
                summary = new
                {
                    upcoming = changes.Count(c => c.Status == PolicyStatus.Upcoming),
                    active = changes.Count(c => c.Status == PolicyStatus.Active),
                    affectedSkus = pf.Skus.Count(s => changes.Any(c => c.Status == PolicyStatus.Upcoming && c.affectedSkus > 0 && s.SoldOn(c.Platform) > 0)),
                },
            });
        });
    }

    static string RangeText(CategoryFee f) => f.MinRate == f.MaxRate ? Fmt.Pct(f.MaxRate) : $"{Fmt.Pct(f.MinRate)}–{Fmt.Pct(f.MaxRate)}";

    static async Task<HashSet<string>> MyCategories(AppDbContext db, int cid) =>
        (await db.Industries.Where(i => i.CompanyId == cid).Select(i => i.Category).ToListAsync()).Where(c => c.Length > 0).ToHashSet();
}
