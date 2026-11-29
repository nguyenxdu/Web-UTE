using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Mô phỏng lợi nhuận mỗi đơn. Mặc định phí lấy theo sàn + loại cửa hàng + danh mục (bảng phí danh mục).
/// Mở từ trang Tính giá (shopId + sku) thì điền sẵn giá, chi phí của SKU và phí theo chính sách đang chọn;
/// "Xác nhận" lưu kết quả về trang Tính giá (POST /api/pricing/from-sim).
/// </summary>
public static class FeeSimEndpoints
{
    public static void MapFeeSimEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/feesim").WithTags("FeeSim").RequireAuthorization();

        g.MapGet("/defaults", async (string? platform, bool? mall, bool? household, string? category, int? shopId, string? sku, string? which,
            ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var co = await CompanyEndpoints.LoadAsync(db, cid);
            var input = new FeeSimInput(Household: household ?? (string.IsNullOrEmpty(co.BusinessType) || BusinessTypes.IsHousehold(co.BusinessType)));
            object? context = null;
            if (shopId is { } sid && !string.IsNullOrEmpty(sku))
            {
                var shop = co.Shops.FirstOrDefault(s => s.Id == sid);
                var s = await db.Skus.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == cid && x.Code == sku);
                if (shop is null || s is null) return Results.NotFound();
                var listing = await db.ShopSkus.AsNoTracking().FirstOrDefaultAsync(x => x.ShopId == sid && x.SkuCode == sku);
                var pol = await db.PlatformPolicies.AsNoTracking().FirstAsync(p => p.CompanyId == cid && p.Platform == shop.Platform);
                var fee = pol.For(which == "cur" ? "cur" : "next");
                var price = listing?.Price > 0 ? listing.Price : s.Price;
                var ads = s.Ads * Platforms.AdsFactor[shop.Platform];
                var cat = co.Industries.FirstOrDefault(i => i.Code == s.Industry)?.Category ?? "Các hạng mục khác";
                var mallPremium = shop.Type == ShopTypes.Mall ? await MallPremium(db, shop.Platform, cat) : 0;
                var tax = FeeSimulator.MarketDefaults(shop.Platform, input.Household).Tax;
                input = input with
                {
                    Platform = shop.Platform, Mall = shop.Type == ShopTypes.Mall, Category = cat,
                    Price = price, Items = 1, SellerVoucher = s.Voucher, Cost = s.Cost, Packaging = s.Pack, OtherCost = s.Ship,
                    Roas = ads > 0 ? Math.Round(price / ads, 2) : 0, ReturnRate = s.ReturnRate,
                    FixedPct = PricingEngine.CommissionRate(fee, s.Industry, shop.Type == ShopTypes.Mall, mallPremium),
                    TransPct = fee.Payment,
                    // Phí mỗi đơn như trang Tính giá: Shopee = hạ tầng + PiShip; TikTok = xử lý đơn 3.000đ; Lazada = hạ tầng
                    PerOrderFee = shop.Platform switch
                    {
                        Platforms.TikTok => PricingEngine.TikTokOrderFee,
                        Platforms.Shopee => fee.Fixed + PricingEngine.ShopeePiShip,
                        _ => fee.Fixed,
                    },
                    TaxPct = tax,
                };
                context = new { shopId = shop.Id, shopCode = shop.CodeFor(co.Code), shopName = shop.Name, sku = s.Code, name = s.Name, which = which == "cur" ? "cur" : "next" };
            }
            else
            {
                var p = Platforms.IsValid(platform) ? platform! : Platforms.Shopee;
                var cat = Categories.Level1.Contains(category) ? category! : input.Category;
                input = await WithMarket(db, input with { Platform = p, Mall = mall ?? false, Category = cat });
            }
            return Results.Ok(new { input, context, categories = Categories.Level1 });
        });

        // Tính kết quả + so sánh 3 sàn (cùng đầu vào, phí mặc định của từng sàn)
        g.MapPost("/", async (FeeSimInput input, AppDbContext db) =>
        {
            if (input.Price < 0 || input.Items < 1 || input.Items > 1000 || input.Roas < 0 || input.FixedPct is < 0 or > 1 || input.TransPct is < 0 or > 1 ||
                input.TaxPct is < 0 or > 1 || input.AffiliatePct is < 0 or > 1 || input.ReturnRate is < 0 or > 1 || input.TargetMargin is < -1 or >= 1)
                return Results.Problem("Giá trị nhập không hợp lệ (tỷ lệ 0–100%, số mặt hàng 1–1000).", statusCode: 400);
            var result = FeeSimulator.Run(input);
            var compare = new List<object>();
            foreach (var p in Platforms.All)
            {
                var other = p == input.Platform ? input : await WithMarket(db, input with { Platform = p });
                var r = FeeSimulator.Run(other);
                compare.Add(new { platform = p, current = p == input.Platform, feePct = r.PlatformFeePct, profit = r.Profit, margin = r.Margin });
            }
            return Results.Ok(new { result, compare });
        });
    }

    /// <summary>Điền phí thị trường mặc định của sàn / loại cửa hàng / danh mục.</summary>
    static async Task<FeeSimInput> WithMarket(AppDbContext db, FeeSimInput i)
    {
        var row = await db.CategoryFees.AsNoTracking().FirstOrDefaultAsync(f => f.Level == 1 && f.Status == "current" && f.Platform == i.Platform &&
                                                                              f.ShopType == (i.Mall ? ShopTypes.Mall : ShopTypes.Normal) && f.Level1 == i.Category);
        var (trans, perOrder, tax) = FeeSimulator.MarketDefaults(i.Platform, i.Household);
        return i with
        {
            FixedPct = row is null ? i.FixedPct : FeeSimulator.DefaultFixedPct(i.Category, row.MinRate, row.MaxRate),
            TransPct = trans, PerOrderFee = perOrder, TaxPct = tax,
            VoucherXtra = i.Platform != Platforms.Lazada && i.VoucherXtra,
        };
    }

    static async Task<double> MallPremium(AppDbContext db, string platform, string category)
    {
        var rows = await db.CategoryFees.AsNoTracking().Where(f => f.Level == 1 && f.Status == "current" && f.Platform == platform && f.Level1 == category).ToListAsync();
        var mall = rows.FirstOrDefault(r => r.ShopType == ShopTypes.Mall)?.MaxRate; var normal = rows.FirstOrDefault(r => r.ShopType == ShopTypes.Normal)?.MaxRate;
        return mall is { } m && normal is { } n ? Math.Max(0, m - n) : 0;
    }
}
