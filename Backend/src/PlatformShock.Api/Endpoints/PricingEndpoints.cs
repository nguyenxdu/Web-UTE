using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Tính giá: chọn sàn → gian hàng → (ngành) → chính sách hiện tại / sắp diễn ra → bảng SKU của shop với các cột phí theo sàn.
/// Xác nhận từng SKU (khóa), sửa phí tùy chọn hàng loạt cho SKU chưa xác nhận; giao diện 2 đề xuất giá bán mới.
/// </summary>
public static class PricingEndpoints
{
    public static void MapPricingEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/pricing").WithTags("Pricing").RequireAuthorization();

        // Ngữ cảnh: các shop của sàn + 2 chính sách (hiện tại / sắp diễn ra, còn N ngày)
        g.MapGet("/context", async (string platform, ClaimsPrincipal u, AppDbContext db) =>
        {
            if (!Platforms.IsValid(platform)) return Results.Problem("Sàn không hợp lệ.", statusCode: 400);
            var cid = u.CompanyId();
            var co = await CompanyEndpoints.LoadAsync(db, cid);
            var pol = await db.PlatformPolicies.AsNoTracking().FirstAsync(p => p.CompanyId == cid && p.Platform == platform);
            var today = DateOnly.FromDateTime(DateTime.Today);
            return Results.Ok(new
            {
                platform,
                shops = co.Shops.Where(s => s.Platform == platform).OrderBy(s => s.Seq)
                    .Select(s => ShopService.View(s, co.Code, co.Industries.ToDictionary(i => i.Code, i => i.Name))),
                columns = PricingEngine.Columns(platform),
                current = new { label = "Đang áp dụng" },
                upcoming = pol.Next is null ? null : new { effective = pol.Effective, daysLeft = pol.Effective is { } e ? Math.Max(0, e.DayNumber - today.DayNumber) : (int?)null },
            });
        });

        g.MapGet("/", async (int shopId, string? which, string? industry, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), shopId);
            if (ctx is null) return Results.NotFound();
            var w = which == "cur" ? "cur" : "next";
            return Results.Ok(Table(ctx, w, industry));
        });

        // Sửa phí tùy chọn của 1 SKU (bị chặn nếu đã xác nhận)
        g.MapPut("/{shopId:int}/{sku}", async (int shopId, string sku, string? which, PricingOptionUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), shopId);
            if (ctx is null || !ctx.Skus.Any(s => s.Code == sku)) return Results.NotFound();
            var e = await Entry(db, ctx, sku, which == "cur" ? "cur" : "next");
            if (e.Confirmed) return Results.Problem("SKU đã xác nhận (đã khóa) – mở khóa trước khi sửa.", statusCode: StatusCodes.Status409Conflict);
            if (req.AffiliatePct is { } a) e.AffiliatePct = a;
            if (req.VoucherOn is { } v) e.VoucherOn = v;
            e.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(Row(ctx, ctx.Skus.First(s => s.Code == sku), e.Which, e));
        });

        // Sửa hàng loạt: chỉ SKU CHƯA xác nhận
        g.MapPost("/bulk", async (PricingBulkRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), req.ShopId);
            if (ctx is null) return Results.NotFound();
            int updated = 0, skipped = 0;
            foreach (var s in ctx.Skus.Where(s => req.Skus is null || req.Skus.Contains(s.Code)))
            {
                var e = await Entry(db, ctx, s.Code, req.Which);
                if (e.Confirmed) { skipped++; continue; }
                if (req.AffiliatePct is { } a) e.AffiliatePct = a;
                if (req.VoucherOn is { } v) e.VoucherOn = v;
                e.UpdatedAt = DateTime.UtcNow;
                updated++;
            }
            await db.SaveChangesAsync();
            return Results.Ok(new { updated, skipped });
        });

        // Xác nhận → khóa SKU và lưu LN sau thay đổi (chuyển sang giao diện 2)
        g.MapPost("/confirm", async (PricingBulkRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), req.ShopId);
            if (ctx is null) return Results.NotFound();
            var n = 0;
            foreach (var s in ctx.Skus.Where(s => req.Skus is null || req.Skus.Contains(s.Code)))
            {
                var e = await Entry(db, ctx, s.Code, req.Which);
                if (e.Confirmed) continue;
                var r = Calc(ctx, s, req.Which, e);
                e.Confirmed = true; e.ProfitBefore = r.ProfitBefore; e.ProfitAfter = r.ProfitAfter; e.Source = "calc"; e.UpdatedAt = DateTime.UtcNow;
                n++;
            }
            db.Log(ctx.Company.Id, $"Xác nhận tính giá {n} SKU – gian hàng {ctx.Shop.CodeFor(ctx.Company.Code)}");
            await db.SaveChangesAsync();
            return Results.Ok(new { confirmed = n });
        });

        g.MapPost("/unconfirm", async (PricingBulkRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), req.ShopId);
            if (ctx is null) return Results.NotFound();
            var list = await db.PricingEntries.Where(e => e.ShopId == req.ShopId && e.Which == req.Which && e.Confirmed && (req.Skus == null || req.Skus.Contains(e.SkuCode))).ToListAsync();
            foreach (var e in list) { e.Confirmed = false; e.UpdatedAt = DateTime.UtcNow; }
            await db.SaveChangesAsync();
            return Results.Ok(new { unlocked = list.Count });
        });

        // Giao diện 2 – đặt tỷ lệ thay đổi LN mong muốn → giá bán đề xuất
        g.MapPut("/{shopId:int}/{sku}/target", async (int shopId, string sku, string? which, PricingTargetRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), shopId);
            if (ctx is null || !ctx.Skus.Any(s => s.Code == sku)) return Results.NotFound();
            var e = await Entry(db, ctx, sku, which == "cur" ? "cur" : "next");
            if (!e.Confirmed) return Results.Problem("Hãy xác nhận SKU ở bước tính phí trước khi đề xuất giá.", statusCode: 400);
            e.TargetPct = req.TargetPct;
            var s = ctx.Skus.First(x => x.Code == sku);
            var r = Calc(ctx, s, e.Which, e);
            e.SuggestedPrice = PricingEngine.Suggest(e.ProfitAfter ?? r.ProfitAfter, req.TargetPct, PricingEngine.OwnCost(s, ctx.Shop.Platform), r.New).Price;
            e.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return Results.Ok(Row(ctx, s, e.Which, e));
        });

        // Mô phỏng → Xác nhận: lưu dữ liệu mô phỏng của SKU vào trang Tính giá, trạng thái đã xác nhận (khóa)
        g.MapPost("/from-sim", async (PricingFromSimRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var ctx = await LoadAsync(db, u.CompanyId(), req.ShopId);
            if (ctx is null) return Results.NotFound();
            var s = ctx.Skus.FirstOrDefault(x => x.Code == req.Sku);
            if (s is null) return Results.Problem("SKU không thuộc gian hàng này.", statusCode: 400);
            var e = await Entry(db, ctx, s.Code, req.Which);
            var r = Calc(ctx, s, req.Which, e);
            e.Confirmed = true; e.Source = "sim"; e.SimJson = req.SimJson;
            e.ProfitBefore = r.ProfitBefore; e.ProfitAfter = req.Profit; e.UpdatedAt = DateTime.UtcNow;
            db.Log(ctx.Company.Id, $"Chốt mô phỏng cho SKU {s.Code} – gian hàng {ctx.Shop.CodeFor(ctx.Company.Code)}");
            await db.SaveChangesAsync();
            return Results.Ok(Row(ctx, s, e.Which, e));
        });
    }

    sealed record Ctx(Company Company, Shop Shop, PlatformPolicy Policy, List<Sku> Skus, Dictionary<string, ShopSku> Listing,
        Dictionary<string, PricingEntry> Entries, double MallPremium);

    static async Task<Ctx?> LoadAsync(AppDbContext db, int cid, int shopId)
    {
        var co = await CompanyEndpoints.LoadAsync(db, cid);
        var shop = co.Shops.FirstOrDefault(s => s.Id == shopId);
        if (shop is null) return null;
        var pol = await db.PlatformPolicies.AsNoTracking().FirstAsync(p => p.CompanyId == cid && p.Platform == shop.Platform);
        var listing = await db.ShopSkus.AsNoTracking().Where(x => x.ShopId == shopId).ToDictionaryAsync(x => x.SkuCode);
        var skus = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid && listing.Keys.Contains(s.Code)).OrderBy(s => s.Id).ToListAsync();
        var entries = await db.PricingEntries.Where(e => e.ShopId == shopId).ToListAsync();
        // Chênh lệch Mall – shop thường của danh mục cấp 1 (theo bảng phí danh mục, mức cao nhất)
        var premium = 0.0;
        if (shop.Type == ShopTypes.Mall)
        {
            var cats = co.Industries.Where(i => shop.Industries.Contains(i.Code)).Select(i => i.Category).ToList();
            var fees = await db.CategoryFees.AsNoTracking().Where(f => f.Level == 1 && f.Status == "current" && f.Platform == shop.Platform && cats.Contains(f.Level1)).ToListAsync();
            var diffs = cats.Select(c => (fees.FirstOrDefault(f => f.Level1 == c && f.ShopType == ShopTypes.Mall)?.MaxRate ?? 0) - (fees.FirstOrDefault(f => f.Level1 == c && f.ShopType == ShopTypes.Normal)?.MaxRate ?? 0)).ToList();
            premium = diffs.Count == 0 ? 0 : Math.Max(0, diffs.Average());
        }
        return new Ctx(co, shop, pol, skus, listing, entries.GroupBy(e => e.SkuCode + "|" + e.Which).ToDictionary(gr => gr.Key, gr => gr.First()), premium);
    }

    static async Task<PricingEntry> Entry(AppDbContext db, Ctx ctx, string sku, string which)
    {
        if (ctx.Entries.TryGetValue(sku + "|" + which, out var e)) return e;
        e = new PricingEntry { CompanyId = ctx.Company.Id, ShopId = ctx.Shop.Id, SkuCode = sku, Which = which };
        db.PricingEntries.Add(e);
        ctx.Entries[sku + "|" + which] = e;
        await Task.CompletedTask;
        return e;
    }

    static double Price(Ctx ctx, Sku s) => ctx.Listing.TryGetValue(s.Code, out var l) && l.Price > 0 ? l.Price : s.Price;

    static PricingEngine.Result Calc(Ctx ctx, Sku s, string which, PricingEntry? e) =>
        PricingEngine.Compute(ctx.Shop.Platform, s, Price(ctx, s), ctx.Policy, which, ctx.Shop.Type == ShopTypes.Mall, ctx.MallPremium,
            new PricingOptions(e?.AffiliatePct ?? 0, e?.VoucherOn ?? false));

    static object Row(Ctx ctx, Sku s, string which, PricingEntry? e)
    {
        var r = Calc(ctx, s, which, e);
        var profitAfter = e is { Confirmed: true, ProfitAfter: { } pa } ? pa : r.ProfitAfter;
        var (target, price) = e?.TargetPct is { } t
            ? PricingEngine.Suggest(profitAfter, t, PricingEngine.OwnCost(s, ctx.Shop.Platform), r.New)
            : (profitAfter, (double?)null);
        return new
        {
            sku = s.Code, name = s.Name, industry = s.Industry, price = Price(ctx, s),
            qty = ctx.Listing.TryGetValue(s.Code, out var l) ? l.Sold : 0,
            fees = r.New.Lines, feesTotal = r.New.Total, feesBase = r.Base.Total,
            profitBefore = r.ProfitBefore, profitAfter, change = profitAfter - r.ProfitBefore,
            affiliatePct = e?.AffiliatePct ?? 0, voucherOn = e?.VoucherOn ?? false,
            confirmed = e?.Confirmed ?? false, source = e?.Source ?? "calc", sim = e?.SimJson,
            targetPct = e?.TargetPct, targetProfit = e?.TargetPct is null ? (double?)null : target, suggestedPrice = e?.SuggestedPrice ?? price,
        };
    }

    static object Table(Ctx ctx, string which, string? industry)
    {
        var rows = ctx.Skus.Where(s => string.IsNullOrEmpty(industry) || industry == "ALL" || s.Industry == industry)
            .Select(s => Row(ctx, s, which, ctx.Entries.GetValueOrDefault(s.Code + "|" + which))).ToList();
        var today = DateOnly.FromDateTime(DateTime.Today);
        return new
        {
            shop = new { ctx.Shop.Id, code = ctx.Shop.CodeFor(ctx.Company.Code), ctx.Shop.Name, ctx.Shop.Platform, ctx.Shop.Type, industries = ctx.Shop.Industries },
            which, hasUpcoming = ctx.Policy.Next is not null, effective = ctx.Policy.Effective,
            daysLeft = ctx.Policy.Effective is { } e ? Math.Max(0, e.DayNumber - today.DayNumber) : (int?)null,
            mallPremium = ctx.MallPremium,
            rates = new
            {
                trans = ctx.Policy.For(which).Payment, fixedPerOrder = ctx.Policy.For(which).Fixed,
                voucher = PricingEngine.VoucherRate(ctx.Shop.Platform), vat = PricingEngine.Vat, pit = PricingEngine.Pit,
            },
            columns = PricingEngine.Columns(ctx.Shop.Platform),
            totalSkus = rows.Count,
            rows,
        };
    }
}
