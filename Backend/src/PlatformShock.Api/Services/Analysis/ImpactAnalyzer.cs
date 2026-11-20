using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Một dòng trong bảng tác động (TN2): một SKU trên một sàn.</summary>
public sealed record ImpactRow(
    string Sku, string Name, string Industry, string Platform, double Price,
    UnitBreakdown Current, UnitBreakdown Next,
    double Delta,            // LN/đơn thay đổi (next − cur)
    double Monthly,          // LN/tháng thay đổi = Delta × sản lượng
    double? KeepMarginPrice, // giá mới để giữ biên LN hiện tại (làm tròn lên 1.000đ)
    string Level,            // bad / warn / ok / grey
    string LevelLabel);

public sealed record PlatformTotal(double Revenue, double Profit, int Qty);
public sealed record Totals(double Revenue, double Profit, Dictionary<string, PlatformTotal> ByPlatform);

/// <summary>
/// Bước 5 + Bước 9 + Bước 10: phân tích kinh doanh, tác động chính sách tới từng SKU,
/// so sánh lợi nhuận cùng SKU giữa các sàn.
/// </summary>
public static class ImpactAnalyzer
{
    public static List<ImpactRow> Rows(Portfolio pf)
    {
        var rows = new List<ImpactRow>();
        foreach (var s in pf.Skus)
            foreach (var p in Platforms.All)
            {
                var a = Breakdown(pf, s, p, Cur);
                var b = Breakdown(pf, s, p, Next);
                var delta = b.Profit - a.Profit;
                var keep = PriceKeepMargin(pf, s, p, a.Margin);
                var (lv, label) = Level(a, b, delta);
                rows.Add(new ImpactRow(s.Code, s.Name, s.Industry, p, s.Price, a, b, delta, delta * s.SoldOn(p),
                    keep is null ? null : RoundUpThousand(keep.Value), lv, label));
            }
        return rows;
    }

    /// <summary>Mức ảnh hưởng: lỗ / không đổi / cao (≥30%) / trung bình (≥10%) / thấp.</summary>
    public static (string Level, string Label) Level(UnitBreakdown a, UnitBreakdown b, double delta)
    {
        if (b.Profit < 0) return ("bad", "Thua lỗ");
        if (delta == 0) return ("grey", "Không đổi");
        var d = a.Profit > 0 ? -delta / a.Profit : 1;
        if (d >= 0.3) return ("bad", "Cao");
        if (d >= 0.1) return ("warn", "Trung bình");
        return ("ok", "Thấp");
    }

    /// <summary>Tổng doanh thu / lợi nhuận tháng theo biểu phí cur hoặc next.</summary>
    public static Totals Totals(Portfolio pf, string which = Cur)
    {
        var byP = Platforms.All.ToDictionary(p => p, _ => new PlatformTotal(0, 0, 0));
        foreach (var s in pf.Skus)
            foreach (var p in Platforms.All)
            {
                var q = s.SoldOn(p);
                var b = Breakdown(pf, s, p, which);
                var t = byP[p];
                byP[p] = new PlatformTotal(t.Revenue + s.Price * q, t.Profit + b.Profit * q, t.Qty + q);
            }
        return new Totals(byP.Values.Sum(x => x.Revenue), byP.Values.Sum(x => x.Profit), byP);
    }

    /// <summary>Hiệu quả từng SKU (cộng dồn 3 sàn) – bảng "Hiệu quả SKU" trên dashboard.</summary>
    public static IEnumerable<object> SkuPerformance(Portfolio pf) =>
        pf.Skus.Select(s =>
        {
            var profit = Platforms.All.Sum(p => UnitProfit(pf, s, p, Cur) * s.SoldOn(p));
            var rev = Platforms.All.Sum(p => s.Price * s.SoldOn(p));
            var m = rev == 0 ? 0 : profit / rev;
            var group = m >= 0.15 ? "Lãi cao" : m > 0 ? "Lãi thấp" : "Thua lỗ";
            return new { sku = s.Code, name = s.Name, revenue = rev, profit, margin = m, group };
        }).OrderByDescending(x => x.profit);

    /// <summary>TN3: so sánh cùng một SKU trên 3 sàn.</summary>
    public static object CompareSku(Portfolio pf, Sku s, string which)
    {
        var b = Platforms.All.ToDictionary(p => p, p => Breakdown(pf, s, p, which));
        var best = Platforms.All.OrderByDescending(p => b[p].Profit).First();
        var others = Platforms.All.Where(p => p != best)
            .Select(p => $"{Platforms.Names[p]} thấp hơn {Fmt.Vnd(b[best].Profit - b[p].Profit)}");
        return new
        {
            sku = s.Code, name = s.Name, which,
            platforms = Platforms.All.Select(p => new
            {
                platform = p, breakdown = b[p], margin = b[p].Margin, qty = s.SoldOn(p), monthlyProfit = b[p].Profit * s.SoldOn(p),
            }),
            best,
            insight = $"{Platforms.Names[best]} mang lại lợi nhuận/đơn cao nhất cho {s.Name} ({Fmt.Vnd(b[best].Profit)}). {string.Join(", ", others)}.",
        };
    }
}
