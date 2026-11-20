using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Giới hạn do người bán thiết lập (đồng/tháng, đơn/ngày).</summary>
public sealed record AllocationInput(double AdsBudget = 60_000_000, double PromoBudget = 30_000_000, double Capacity = 400);

/// <summary>
/// Bước 12 – Smart Platform Allocation: đề xuất phân bổ tồn kho, ngân sách QC/KM giữa các sàn
/// nhằm tối đa LN toàn gian hàng (không tối ưu riêng lẻ từng SKU).
/// ponytail: phân bổ tỉ lệ theo (LN/đơn dương sau chính sách mới × sản lượng);
/// thay bằng bài toán tối ưu có ràng buộc (LP) ở giai đoạn 2.
/// </summary>
public static class Allocator
{
    public static object Run(Portfolio pf, AllocationInput input)
    {
        var rows = pf.Skus.Select(s =>
        {
            var score = Platforms.All.ToDictionary(p => p, p => Math.Max(UnitProfit(pf, s, p, Next), 0) * s.SoldOn(p));
            var tot = score.Values.Sum();
            var share = Platforms.All.ToDictionary(p => p, p => tot == 0 ? 0 : score[p] / tot);
            var top = Platforms.All.OrderByDescending(p => score[p]).First();
            return new
            {
                sku = s.Code, name = s.Name, stock = s.Stock,
                top = tot > 0 ? top : null,          // null = không sàn nào có lãi
                share,
                stockAllocation = Platforms.All.ToDictionary(p => p, p => Math.Round(s.Stock * share[p])),
                stopPush = Platforms.All.Where(p => UnitProfit(pf, s, p, Next) <= 0).ToArray(), // nên dừng đẩy bán
                score,
            };
        }).ToList();

        var pScore = Platforms.All.ToDictionary(p => p, p => rows.Sum(r => r.score[p]));
        var all = pScore.Values.Sum();
        var pShare = Platforms.All.ToDictionary(p => p, p => all == 0 ? 0 : pScore[p] / all);

        var ordersPerDay = pf.Skus.Sum(s => Platforms.All.Sum(s.SoldOn)) / 30.0;
        return new
        {
            input,
            ordersPerDay,
            overCapacity = ordersPerDay > input.Capacity,
            capacityNote = ordersPerDay > input.Capacity
                ? $"Dự kiến ~{ordersPerDay:F0} đơn/ngày, vượt năng lực {input.Capacity:F0} đơn/ngày. Cần tăng nhân sự kho hoặc giảm phân bổ cho SKU lợi nhuận thấp."
                : $"Dự kiến ~{ordersPerDay:F0} đơn/ngày, trong giới hạn năng lực vận hành.",
            platforms = Platforms.All.Select(p => new
            {
                platform = p,
                weight = pShare[p],
                expectedProfit = pScore[p],
                adsBudget = input.AdsBudget * pShare[p],
                promoBudget = input.PromoBudget * pShare[p],
                stock = Math.Round(rows.Sum(r => r.stock * r.share[p])),
            }),
            skus = rows.Select(r => new { r.sku, r.name, r.stock, r.top, r.share, r.stockAllocation, r.stopPush }),
        };
    }

    /// <summary>Thứ tự ưu tiên sàn theo LN dự kiến (dùng cho trợ lý AI).</summary>
    public static List<(string Platform, double Share)> Ranking(Portfolio pf)
    {
        var score = Platforms.All.ToDictionary(p => p, p => pf.Skus.Sum(s => Math.Max(UnitProfit(pf, s, p, Next), 0) * s.SoldOn(p)));
        var all = score.Values.Sum();
        return Platforms.All.OrderByDescending(p => score[p]).Select(p => (p, all == 0 ? 0 : score[p] / all)).ToList();
    }
}
