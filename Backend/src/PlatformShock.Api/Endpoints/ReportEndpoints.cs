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
/// Giai đoạn 5 – B13 Báo cáo & đề xuất (chấp nhận / từ chối / điều chỉnh)
/// và B14 Theo dõi hiệu quả thực tế (dự báo vs thực tế).
/// </summary>
public static class ReportEndpoints
{
    public static void MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/report").WithTags("Report").RequireAuthorization();

        // Báo cáo tổng hợp + đề xuất AI kèm trạng thái quyết định
        g.MapGet("/recommendations", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var pf = await Portfolio.LoadAsync(db, cid);
            var recs = RecommendationBuilder.Build(pf);
            var decisions = await db.Decisions.AsNoTracking().Where(d => d.CompanyId == cid).ToDictionaryAsync(d => d.RecommendationId, d => d.Status);
            var custom = await db.CustomRecommendations.AsNoTracking().Where(c => c.CompanyId == cid).OrderBy(c => c.Id).ToListAsync();
            return Results.Ok(new
            {
                summary = RecommendationBuilder.Summary(pf, recs),
                handled = recs.Count(r => decisions.ContainsKey(r.Id)),
                items = recs.Select(r => new { recommendation = r, decision = decisions.GetValueOrDefault(r.Id) }),
                custom,
                note = "AI chỉ hỗ trợ ra quyết định; người bán là người quyết định cuối cùng và tự thực hiện thay đổi trên gian hàng.",
            });
        });

        // Chấp nhận (ok) / từ chối (no) một đề xuất AI
        g.MapPut("/recommendations/{id}/decision", async (string id, DecisionRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var recs = RecommendationBuilder.Build(await Portfolio.LoadAsync(db, cid));
            if (recs.All(r => r.Id != id)) return Results.NotFound();
            var d = await db.Decisions.FirstOrDefaultAsync(x => x.CompanyId == cid && x.RecommendationId == id);
            if (d is null) db.Decisions.Add(d = new RecommendationDecision { CompanyId = cid, RecommendationId = id });
            d.Status = req.Status;
            d.DecidedAt = DateTime.UtcNow;
            db.Log(cid, $"{(req.Status == "ok" ? "Chấp nhận" : "Từ chối")} đề xuất {id}");
            await db.SaveChangesAsync();
            return Results.Ok(new { id, status = d.Status });
        });

        // Hoàn tác quyết định
        g.MapDelete("/recommendations/{id}/decision", async (string id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var n = await db.Decisions.Where(x => x.CompanyId == cid && x.RecommendationId == id).ExecuteDeleteAsync();
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });

        // Người bán chọn một kịch bản từ màn mô phỏng → lưu thành đề xuất (server tự tính lại số liệu)
        g.MapPost("/custom", async (CustomRecommendationRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var pf = await Portfolio.LoadAsync(db, cid);
            var s = pf.FindSku(req.Sku);
            if (s is null) return Results.NotFound();
            if (!Platforms.IsValid(req.Platform)) return Results.Problem("Sàn không hợp lệ.", statusCode: 400);
            if (AnalysisEndpoints.InvalidWhatIf(req.WhatIf) is { } err) return Results.Problem(err, statusCode: 400);
            var sc = Simulator.Run(pf, s, req.Platform, req.Elasticity ?? Simulator.DefaultElasticity, req.WhatIf).Scenarios.First(x => x.Key == req.ScenarioKey);
            var rec = new CustomRecommendation
            {
                CompanyId = cid, SkuCode = s.Code, Platform = req.Platform, Scenario = sc.Name, Price = sc.Price, Profit = sc.Profit, VsBase = sc.VsBase,
            };
            db.CustomRecommendations.Add(rec);
            db.Log(cid, $"Thêm đề xuất \"{sc.Name}\" cho {s.Code} trên {Platforms.Names[req.Platform]}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/report/custom/{rec.Id}", rec);
        });

        g.MapDelete("/custom/{id:int}", async (int id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var n = await db.CustomRecommendations.Where(x => x.CompanyId == u.CompanyId() && x.Id == id).ExecuteDeleteAsync();
            return n == 0 ? Results.NotFound() : Results.NoContent();
        });

        // B14: theo dõi LN thực tế vs dự báo; độ chính xác = 1 − MAPE trên các tuần đã có số thực tế
        g.MapGet("/tracking", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var pts = await db.TrackingPoints.AsNoTracking().Where(t => t.CompanyId == cid).OrderBy(t => t.Week).ToListAsync();
            var done = pts.Where(p => p.Actual is not null && p.Actual != 0).ToList();
            double? mape = done.Count == 0 ? null : done.Average(p => Math.Abs(p.Actual!.Value - p.Forecast) / Math.Abs(p.Actual.Value));
            var applied = await db.Decisions.CountAsync(d => d.CompanyId == cid && d.Status == "ok") + await db.CustomRecommendations.CountAsync(c => c.CompanyId == cid);
            return Results.Ok(new
            {
                points = pts.Select(p => new { p.Week, label = $"Tuần {p.Week}", p.Forecast, p.Actual }),
                accuracy = mape is null ? (double?)null : 1 - mape,
                mape,
                actualTotal = done.Sum(p => p.Actual!.Value),
                forecastTotal = done.Sum(p => p.Forecast),
                appliedRecommendations = applied,
                unit = "triệu đồng/tuần",
            });
        });

        // Nhập số thực tế (hoặc dự báo) của một tuần; tuần mới được tạo nếu chưa có
        g.MapPut("/tracking/{week:int}", async (int week, TrackingUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            if (week is < 1 or > 520) return Results.Problem("Tuần không hợp lệ.", statusCode: 400);
            var cid = u.CompanyId();
            var p = await db.TrackingPoints.FirstOrDefaultAsync(t => t.CompanyId == cid && t.Week == week);
            if (p is null)
            {
                if (req.Forecast is null) return Results.Problem("Tuần mới cần có giá trị dự báo (forecast).", statusCode: 400);
                db.TrackingPoints.Add(p = new TrackingPoint { CompanyId = cid, Week = week });
            }
            if (req.Forecast is { } f) p.Forecast = f;
            p.Actual = req.Actual;
            db.Log(cid, $"Cập nhật kết quả thực tế tuần {week}");
            await db.SaveChangesAsync();
            return Results.Ok(p);
        });
    }
}
