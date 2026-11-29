using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Giai đoạn 2 & 4 – Phân tích kinh doanh và tối ưu lợi nhuận:
/// B5 Dashboard/Baseline (M4), B9 tác động SKU (TN2), B10 so sánh đa sàn (TN3),
/// B11 mô phỏng chiến lược, B12 phân bổ đa sàn.
/// </summary>
public static class AnalysisEndpoints
{
    public static void MapAnalysisEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/analysis").WithTags("Analysis").RequireAuthorization();

        // B5: Dashboard tổng quan + Baseline
        g.MapGet("/dashboard", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var pf = await Portfolio.LoadAsync(db, cid);
            var c = ImpactAnalyzer.Totals(pf, FeeEngine.Cur);
            var n = ImpactAnalyzer.Totals(pf, FeeEngine.Next);
            var rows = ImpactAnalyzer.Rows(pf);
            var losing = rows.Where(r => r.Current.Profit < 0).ToList();
            var stats = await db.MonthlyStats.AsNoTracking().Where(m => m.CompanyId == cid).OrderBy(m => m.Order).ToListAsync();
            var months = stats.Select(m => m.Month).Distinct().ToList();
            var company = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == cid);

            // Tăng trưởng doanh thu tháng gần nhất so với tháng trước (từ lịch sử)
            double? growth = null;
            if (months.Count >= 2)
            {
                double Rev(string m) => stats.Where(s => s.Month == m).Sum(s => s.Revenue);
                var prev = Rev(months[^2]);
                growth = prev == 0 ? null : Rev(months[^1]) / prev - 1;
            }

            var summary = new List<string>();
            if (months.Count >= 2)
            {
                var fastest = Platforms.All.Select(p => (p, g: Growth(stats, p, months[0], months[^1]))).OrderByDescending(x => x.g).First();
                summary.Add($"{Platforms.Names[fastest.p]} tăng trưởng nhanh nhất ({(fastest.g >= 0 ? "+" : "")}{Fmt.Pct(fastest.g, 0)} doanh thu trong {months.Count} tháng).");
            }
            foreach (var p in Platforms.All.Where(pf.HasChange))
                summary.Add($"{Platforms.Names[p]} thay đổi phí từ {Fmt.Date(pf.Policy(p).Effective)}.");
            summary.Add($"Nếu giữ nguyên chiến lược, LN toàn gian hàng giảm khoảng {Fmt.Mil(c.Profit - n.Profit)}/tháng sau chính sách mới.");
            summary.Add(losing.Count > 0
                ? $"{losing[0].Name} đang lỗ trên {Platforms.Names[losing[0].Platform]}, nên xem lại giá bán hoặc chuyển ưu tiên sang sàn khác."
                : "Không có SKU nào đang lỗ.");

            return Results.Ok(new
            {
                dataFile = company.DataFile,
                simulatedData = company.DataFile == SeedData.SampleFileName,
                kpi = new
                {
                    revenue = c.Revenue, profit = c.Profit, margin = c.Revenue == 0 ? 0 : c.Profit / c.Revenue,
                    revenueGrowth = growth,
                    profitAfterPolicy = n.Profit, profitDrop = c.Profit - n.Profit,
                    affectedSkus = rows.Where(r => r.Delta < 0).Select(r => r.Sku).Distinct().Count(),
                    totalSkus = pf.Skus.Count,
                    losingPairs = losing.Count,
                },
                byPlatform = Platforms.All.Select(p => new
                {
                    platform = p, revenue = c.ByPlatform[p].Revenue, profit = c.ByPlatform[p].Profit,
                    profitAfterPolicy = n.ByPlatform[p].Profit, qty = c.ByPlatform[p].Qty,
                    revenueShare = c.Revenue == 0 ? 0 : c.ByPlatform[p].Revenue / c.Revenue,
                }),
                history = new
                {
                    months,
                    revenue = Platforms.All.ToDictionary(p => p, p => stats.Where(s => s.Platform == p).Select(s => s.Revenue)),
                    profit = Platforms.All.ToDictionary(p => p, p => stats.Where(s => s.Platform == p).Select(s => s.Profit)),
                },
                skuPerformance = ImpactAnalyzer.SkuPerformance(pf),
                summary,
            });
        });

        // Nội dung 2 – Dashboard tổng quan có bộ lọc thời gian / sàn / gian hàng / ngành
        // VD /api/analysis/overview?period=3m&platform=SHO&shops=3,4&industry=NGB  (period: 7d|30d|3m|6m|custom&from=&to=)
        g.MapGet("/overview", async (string? period, DateOnly? from, DateOnly? to, string? platform, string? shops, string? industry, double? marginAlert,
            ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            if (period == "custom" && (from is null || to is null || to < from))
                return Results.Problem("Khoảng thời gian tùy chỉnh không hợp lệ (cần từ ngày ≤ đến ngày).", statusCode: 400);
            var ids = (shops ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var v) ? v : -1).Where(v => v > 0).ToList();
            var filter = new OverviewFilter(period ?? "30d", from, to, platform, ids, industry, marginAlert is > 0 and < 1 ? marginAlert.Value : 0.10);
            var pf = await Portfolio.LoadAsync(db, cid);
            var company = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == cid);
            var shopList = await db.Shops.AsNoTracking().Where(s => s.CompanyId == cid).ToListAsync();
            var listing = await db.ShopSkus.AsNoTracking().Where(s => s.CompanyId == cid).ToListAsync();
            var stats = await db.MonthlyStats.AsNoTracking().Where(m => m.CompanyId == cid).ToListAsync();
            return Results.Ok(new
            {
                dataFile = company.DataFile, simulatedData = company.DataFile == SeedData.SampleFileName,
                overview = Overview.Build(pf, shopList, company.Code, listing, stats, filter),
            });
        });

        // B9 – TN2: bảng tác động chính sách tới từng SKU trên từng sàn
        g.MapGet("/impact", async (string? platform, string? industry, string? sort, ClaimsPrincipal u, AppDbContext db) =>
        {
            var pf = await Portfolio.LoadAsync(db, u.CompanyId());
            var rows = ImpactAnalyzer.Rows(pf)
                .Where(r => string.IsNullOrEmpty(platform) || platform == "ALL" || r.Platform == platform)
                .Where(r => string.IsNullOrEmpty(industry) || industry == "ALL" || r.Industry == industry);
            rows = sort == "margin" ? rows.OrderBy(r => r.Next.Margin) : rows.OrderBy(r => r.Monthly);
            var list = rows.ToList();
            var earliest = Platforms.All.Where(pf.HasChange).Select(p => (p, d: pf.Policy(p).Effective)).Where(x => x.d is not null).OrderBy(x => x.d).FirstOrDefault();
            return Results.Ok(new
            {
                summary = new
                {
                    affectedPairs = list.Count(r => r.Delta < 0),
                    totalPairs = list.Count,
                    monthlyProfitChange = list.Sum(r => r.Monthly),
                    earliestEffective = earliest.d,
                    earliestPlatform = earliest.p,
                    turnToLoss = list.Count(r => r.Next.Profit < 0 && r.Current.Profit >= 0),
                },
                formula = "Giá giữ biên = (giá vốn + đóng gói + ship + QC + voucher + phí cố định/đơn) ÷ (1 − %phí sàn mới − biên LN hiện tại).",
                rows = list,
            });
        });

        // B10 – TN3: so sánh cùng SKU trên 3 sàn (which = cur | next)
        g.MapGet("/compare/{sku}", async (string sku, string? which, ClaimsPrincipal u, AppDbContext db) =>
        {
            var pf = await Portfolio.LoadAsync(db, u.CompanyId());
            var s = pf.FindSku(sku);
            return s is null ? Results.NotFound() : Results.Ok(ImpactAnalyzer.CompareSku(pf, s, which == FeeEngine.Cur ? FeeEngine.Cur : FeeEngine.Next));
        });

        // B11: mô phỏng 4 kịch bản + What-if, AI chọn phương án LN cao nhất
        g.MapPost("/simulate", async (SimulateRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var pf = await Portfolio.LoadAsync(db, u.CompanyId());
            var s = pf.FindSku(req.Sku);
            if (s is null) return Results.NotFound();
            if (!Platforms.IsValid(req.Platform)) return Results.Problem("Sàn không hợp lệ.", statusCode: 400);
            if (InvalidWhatIf(req.WhatIf) is { } err) return Results.Problem(err, statusCode: 400);
            var result = Simulator.Run(pf, s, req.Platform, req.Elasticity ?? Simulator.DefaultElasticity, req.WhatIf);
            var pol = pf.Policy(req.Platform);
            return Results.Ok(new
            {
                result,
                context = new
                {
                    price = s.Price, qty = s.SoldOn(req.Platform), stock = s.Stock, hasChange = pol.Next is not null,
                    effective = pol.Effective,
                    feePctCurrent = FeeEngine.FeePct(pf, req.Platform, s.Industry, FeeEngine.Cur),
                    feePctNext = FeeEngine.FeePct(pf, req.Platform, s.Industry, FeeEngine.Next),
                    fixedCurrent = FeeEngine.FeeFixed(pf, req.Platform, FeeEngine.Cur),
                    fixedNext = FeeEngine.FeeFixed(pf, req.Platform, FeeEngine.Next),
                },
            });
        });

        // B12: phân bổ đa sàn theo ngân sách & năng lực
        g.MapGet("/allocate", async (double? adsBudget, double? promoBudget, double? capacity, ClaimsPrincipal u, AppDbContext db) =>
        {
            var input = new AllocationInput(adsBudget ?? 60_000_000, promoBudget ?? 30_000_000, capacity ?? 400);
            if (input.AdsBudget < 0 || input.PromoBudget < 0 || input.Capacity <= 0)
                return Results.Problem("Ngân sách phải ≥ 0 và năng lực xử lý > 0.", statusCode: 400);
            return Results.Ok(Allocator.Run(await Portfolio.LoadAsync(db, u.CompanyId()), input));
        });
    }

    /// <summary>Giới hạn What-if giống thanh trượt UI: giá ±50%, voucher/QC −100%…+300%, phí 0–20 điểm %.</summary>
    internal static string? InvalidWhatIf(WhatIf? w) => w switch
    {
        null => null,
        { Price: < -50 or > 50 } => "What-if: thay đổi giá trong khoảng −50%…+50%.",
        { Voucher: < -100 or > 300 } or { Ads: < -100 or > 300 } => "What-if: voucher/QC trong khoảng −100%…+300%.",
        { Fee: < 0 or > 20 } => "What-if: phí tăng thêm 0–20 điểm %.",
        _ => null,
    };

    static double Growth(List<MonthlyStat> stats, string p, string first, string last)
    {
        var a = stats.Where(s => s.Platform == p && s.Month == first).Sum(s => s.Revenue);
        var b = stats.Where(s => s.Platform == p && s.Month == last).Sum(s => s.Revenue);
        return a == 0 ? 0 : b / a - 1;
    }
}
