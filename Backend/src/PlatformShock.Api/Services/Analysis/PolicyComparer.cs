using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Một ô so sánh: giá trị hiện tại → sau thay đổi (số) hoặc mô tả văn bản.</summary>
public sealed record CompareCell(string Platform, double? Current, double? Next, bool Changed, string? Text, string? Unit);
public sealed record CompareRow(string Criterion, List<CompareCell> Cells);
public sealed record PlatformCost(string Platform, double Current, double Next, double NextPct);

/// <summary>
/// Bước 7 (TN1) – So sánh chính sách giữa các sàn theo bộ lọc: sàn, nhóm chính sách, ngành, giá mẫu.
/// Không kết luận "sàn rẻ nhất" chỉ dựa vào một mức phí: luôn tính TỔNG phí cho đơn mẫu.
/// </summary>
public static class PolicyComparer
{
    public static object Compare(Portfolio pf, IReadOnlyList<string> platforms, IReadOnlyList<string> groups, string industry, double price)
    {
        var rows = new List<CompareRow>();
        void Num(string label, Func<FeeSet, double> get, string unit) => rows.Add(new CompareRow(label, platforms.Select(p =>
        {
            var pol = pf.Policy(p);
            var a = get(pol.Current);
            var b = pol.Next is null ? a : get(pol.Next);
            return new CompareCell(p, a, b, Math.Abs(a - b) > 1e-12, null, unit);
        }).ToList()));
        void Txt(string label, Func<PlatformPolicy, string> get) =>
            rows.Add(new CompareRow(label, platforms.Select(p => new CompareCell(p, null, null, false, get(pf.Policy(p)), null)).ToList()));

        if (groups.Contains(PolicyGroups.Commission)) Num($"Phí cố định/hoa hồng ({pf.IndustryName(industry)})", f => f.CommissionFor(industry), "%");
        if (groups.Contains(PolicyGroups.Payment)) Num("Phí thanh toán", f => f.Payment, "%");
        if (groups.Contains(PolicyGroups.Service))
        {
            Num("Phí dịch vụ & chương trình", f => f.Service, "%");
            Num("Phí cố định/đơn", f => f.Fixed, "đ");
        }
        if (groups.Contains(PolicyGroups.Shipping)) Txt("Vận chuyển", x => x.Shipping);
        if (groups.Contains(PolicyGroups.Returns)) Txt("Hoàn tiền & trả hàng", x => x.Returns);
        if (groups.Contains(PolicyGroups.Promo)) Txt("Điều kiện khuyến mãi", x => x.Promo);
        if (groups.Contains(PolicyGroups.Ads)) Txt("Quảng cáo & hỗ trợ", x => x.AdsInfo);
        Txt("Ngày hiệu lực thay đổi", x => x.Next is null ? "Không có thay đổi" : Fmt.Date(x.Effective));

        // Tổng phí sàn cho một đơn mẫu, sắp xếp từ thấp đến cao theo biểu phí mới
        var costs = platforms.Select(p => new PlatformCost(p,
                price * FeePct(pf, p, industry, Cur) + FeeFixed(pf, p, Cur),
                price * FeePct(pf, p, industry, Next) + FeeFixed(pf, p, Next),
                0))
            .Select(c => c with { NextPct = price == 0 ? 0 : c.Next / price })
            .OrderBy(c => c.Next).ToList();

        var insights = new List<string>();
        if (costs.Count > 0)
            insights.Add($"Với đơn {Fmt.Vnd(price)} ngành {pf.IndustryName(industry)}, {Platforms.Names[costs[0].Platform]} có tổng phí sàn thấp nhất ({Fmt.Vnd(costs[0].Next)}) sau khi chính sách mới có hiệu lực.");
        foreach (var p in platforms.Where(pf.HasChange))
            insights.Add($"{Platforms.Names[p]}: {DescribeChange(pf, p, industry)} từ {Fmt.Date(pf.Policy(p).Effective)}.");
        insights.Add("Lưu ý: không kết luận sàn rẻ nhất chỉ dựa vào một mức phí – cần xem lợi nhuận thực tế theo SKU (chi phí QC, vận hành khác nhau giữa các sàn).");

        return new { industry, price, rows, costs, cheapest = costs.FirstOrDefault()?.Platform, insights };
    }

    /// <summary>Mô tả ngắn các thay đổi phí của một sàn cho một ngành, VD "hoa hồng 10% → 13%, phí cố định 0đ → 3.000đ/đơn".</summary>
    public static string DescribeChange(Portfolio pf, string platform, string industry)
    {
        var pol = pf.Policy(platform);
        if (pol.Next is null) return "không có thay đổi";
        var parts = new List<string>();
        void Add(string name, double a, double b, bool money)
        {
            if (Math.Abs(a - b) < 1e-12) return;
            parts.Add(money ? $"{name} {Fmt.Vnd(a)} → {Fmt.Vnd(b)}/đơn" : $"{name} {Fmt.Pct(a, 0)} → {Fmt.Pct(b, 0)}");
        }
        Add("phí cố định/hoa hồng", pol.Current.CommissionFor(industry), pol.Next.CommissionFor(industry), false);
        Add("phí thanh toán", pol.Current.Payment, pol.Next.Payment, false);
        Add("phí dịch vụ", pol.Current.Service, pol.Next.Service, false);
        Add("phí cố định", pol.Current.Fixed, pol.Next.Fixed, true);
        return parts.Count == 0 ? "không đổi với ngành này" : string.Join(", ", parts);
    }
}
