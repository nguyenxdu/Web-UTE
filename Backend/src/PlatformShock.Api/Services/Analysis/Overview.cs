using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Bộ lọc Dashboard: thời gian, sàn, gian hàng, ngành.</summary>
public sealed record OverviewFilter(string Period = "30d", DateOnly? From = null, DateOnly? To = null,
    string? Platform = null, IReadOnlyCollection<int>? ShopIds = null, string? Industry = null, double MarginAlert = 0.10);

/// <summary>Một "dòng bán": SKU trên một shop (hoặc một sàn nếu chưa phân bổ shop) với sản lượng tháng.</summary>
public sealed record SalesUnit(Sku Sku, string Platform, Shop? Shop, double Price, int Qty);

/// <summary>Trạng thái SKU sau mô phỏng chính sách mới (Dashboard – bảng hiệu suất sản phẩm).</summary>
public static class SkuStatus
{
    public const string Loss = "Nguy cơ thua lỗ";
    public const string Strong = "Giảm mạnh";
    public const string Watch = "Cần theo dõi";
    public const string Note = "Lưu ý";
    public const string Better = "Cải thiện";
    public const string Same = "Không đổi";

    /// <summary>
    /// Mức thay đổi LN = (LN sau − LN trước) / LN trước. LN sau ≤ 0 luôn là "Nguy cơ thua lỗ" (ưu tiên hơn mức %).
    /// Giảm ≥10% Giảm mạnh · 5–&lt;10% Cần theo dõi · &lt;5% Lưu ý · tăng Cải thiện.
    /// </summary>
    public static (string Status, string Tone, int Priority) Classify(double before, double after)
    {
        if (after <= 0) return (Loss, "bad", 0);
        var change = ChangeRate(before, after);
        if (change > 0) return (Better, "ok", 5);
        if (change == 0) return (Same, "grey", 6);
        if (change <= -0.10) return (Strong, "bad", 1);
        if (change <= -0.05) return (Watch, "warn", 2);
        return (Note, "", 3);
    }

    public static double ChangeRate(double before, double after) =>
        before == 0 ? (after == 0 ? 0 : Math.Sign(after)) : (after - before) / Math.Abs(before);
}

/// <summary>
/// Dashboard tổng quan (Nội dung 2). Số liệu là baseline tháng gần nhất từ file dữ liệu × số ngày của kỳ / 30;
/// so sánh kỳ trước lấy từ lịch sử doanh thu/lợi nhuận theo tháng.
/// ponytail: khi có dữ liệu đơn hàng theo ngày (API sàn – giai đoạn 2) thay hệ số kỳ bằng tổng thực tế theo ngày.
/// </summary>
public static class Overview
{
    public static double PeriodDays(OverviewFilter f) => f.Period switch
    {
        "7d" => 7, "30d" => 30, "3m" => 90, "6m" => 180,
        "custom" when f.From is { } a && f.To is { } b && b >= a => b.DayNumber - a.DayNumber + 1,
        _ => 30,
    };

    /// <summary>Các dòng bán sau khi lọc sàn / shop / ngành.</summary>
    public static List<SalesUnit> Units(Portfolio pf, IReadOnlyList<Shop> shops, IReadOnlyList<ShopSku> listing, OverviewFilter f)
    {
        var shopById = shops.ToDictionary(s => s.Id);
        var units = new List<SalesUnit>();
        foreach (var s in pf.Skus)
        {
            if (!string.IsNullOrEmpty(f.Industry) && f.Industry != "ALL" && s.Industry != f.Industry) continue;
            var rows = listing.Where(r => r.SkuCode.Equals(s.Code, StringComparison.OrdinalIgnoreCase) && shopById.ContainsKey(r.ShopId)).ToList();
            foreach (var p in Platforms.All)
            {
                var mine = rows.Where(r => shopById[r.ShopId].Platform == p).ToList();
                foreach (var r in mine) units.Add(new SalesUnit(s, p, shopById[r.ShopId], r.Price > 0 ? r.Price : s.Price, r.Sold));
                var rest = s.SoldOn(p) - mine.Sum(r => r.Sold); // sản lượng chưa phân bổ vào shop nào
                if (rest > 0) units.Add(new SalesUnit(s, p, null, s.Price, rest));
            }
        }
        return units.Where(u => u.Qty > 0)
            .Where(u => !Platforms.IsValid(f.Platform) || u.Platform == f.Platform)
            .Where(u => f.ShopIds is not { Count: > 0 } || (u.Shop is not null && f.ShopIds.Contains(u.Shop.Id)))
            .ToList();
    }

    sealed record Agg(double Revenue, double Cost, double Commission, double Payment, double Service, double Fixed, double Ads, double Voucher, double Ops, double Profit)
    {
        public double PlatformFees => Commission + Payment + Service + Fixed;
        public double TotalCost => Cost + PlatformFees + Ads + Voucher + Ops;
        public static readonly Agg Zero = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        public Agg Add(Agg o) => new(Revenue + o.Revenue, Cost + o.Cost, Commission + o.Commission, Payment + o.Payment, Service + o.Service,
            Fixed + o.Fixed, Ads + o.Ads, Voucher + o.Voucher, Ops + o.Ops, Profit + o.Profit);
    }

    /// <summary>Tổng chi tiết của một dòng bán trong một tháng theo biểu phí cur/next.</summary>
    static Agg Monthly(Portfolio pf, SalesUnit u, string which)
    {
        var fee = pf.Policy(u.Platform).For(which);
        var b = Breakdown(pf, u.Sku, u.Platform, which, u.Price);
        var q = u.Qty;
        return new Agg(u.Price * q, b.Cost * q, u.Price * fee.CommissionFor(u.Sku.Industry) * q, u.Price * fee.Payment * q, u.Price * fee.Service * q,
            fee.Fixed * q, b.Ads * q, b.Voucher * q, b.Ops * q, b.Profit * q);
    }

    static Agg Sum(Portfolio pf, IEnumerable<SalesUnit> units, string which) => units.Aggregate(Agg.Zero, (a, u) => a.Add(Monthly(pf, u, which)));

    public static object Build(Portfolio pf, IReadOnlyList<Shop> shops, string companyCode, IReadOnlyList<ShopSku> listing,
        IReadOnlyList<MonthlyStat> stats, OverviewFilter f)
    {
        var days = PeriodDays(f);
        var k = days / 30.0;
        var units = Units(pf, shops, listing, f);
        var allUnits = Units(pf, shops, listing, f with { Platform = null, ShopIds = null, Industry = null });
        var cur = Sum(pf, units, Cur);
        var next = Sum(pf, units, Next);
        var all = Sum(pf, allUnits, Cur);

        // ---- Lịch sử theo tháng (lọc sàn), quy đổi theo tỷ trọng doanh thu của shop/ngành đã chọn ----
        var months = stats.OrderBy(s => s.Order).Select(s => s.Month).Distinct().ToList();
        string[] platformScope = Platforms.IsValid(f.Platform) ? [f.Platform!] : Platforms.All;
        var scopeRevenue = Sum(pf, allUnits.Where(u => platformScope.Contains(u.Platform)), Cur).Revenue;
        var share = scopeRevenue == 0 ? 0 : cur.Revenue / scopeRevenue;     // 1 nếu không lọc shop/ngành
        double Hist(string m, Func<MonthlyStat, double> sel) => stats.Where(s => s.Month == m && platformScope.Contains(s.Platform)).Sum(sel) * 1e6 * share;
        var showMonths = Math.Clamp((int)Math.Ceiling(days / 30.0), 3, Math.Max(3, months.Count));
        var chartMonths = months.TakeLast(showMonths).ToList();

        // So sánh kỳ trước: N tháng gần nhất vs N tháng trước đó (N = số tháng của kỳ, tối thiểu 1)
        var n = Math.Max(1, (int)Math.Round(days / 30.0));
        double? Growth(Func<MonthlyStat, double> sel)
        {
            if (months.Count < 2) return null;
            var nn = Math.Min(n, months.Count / 2);
            var now = months.TakeLast(nn).Sum(m => Hist(m, sel));
            var prev = months.SkipLast(nn).TakeLast(nn).Sum(m => Hist(m, sel));
            return prev == 0 ? null : now / prev - 1;
        }
        var revG = Growth(s => s.Revenue);
        var proG = Growth(s => s.Profit);
        double? costG = null, marginD = null;
        if (months.Count >= 2)
        {
            var nn = Math.Min(n, months.Count / 2);
            double Cost(IEnumerable<string> ms) => ms.Sum(m => Hist(m, s => s.Revenue) - Hist(m, s => s.Profit));
            double Margin(IEnumerable<string> ms) { var r = ms.Sum(m => Hist(m, s => s.Revenue)); return r == 0 ? 0 : ms.Sum(m => Hist(m, s => s.Profit)) / r; }
            var c1 = Cost(months.TakeLast(nn)); var c0 = Cost(months.SkipLast(nn).TakeLast(nn));
            costG = c0 == 0 ? null : c1 / c0 - 1;
            marginD = Margin(months.TakeLast(nn)) - Margin(months.SkipLast(nn).TakeLast(nn));
        }

        // ---- Cơ cấu chi phí ----
        var costItems = new (string Key, string Label, double Value)[]
        {
            ("cost", "Giá vốn hàng bán", cur.Cost), ("commission", "Phí cố định / hoa hồng sàn", cur.Commission),
            ("payment", "Phí thanh toán / giao dịch", cur.Payment), ("service", "Phí dịch vụ & chương trình", cur.Service),
            ("fixed", "Phí cố định theo đơn", cur.Fixed), ("ads", "Quảng cáo", cur.Ads), ("voucher", "Khuyến mãi / voucher", cur.Voucher),
            ("ops", "Đóng gói & vận chuyển", cur.Ops),
        }.Where(x => x.Value > 0).OrderByDescending(x => x.Value).ToList();
        var totalCost = cur.TotalCost;

        // ---- Hiệu suất SKU (theo SKU × sàn, gộp các shop) ----
        var shopCode = (Shop s) => s.CodeFor(companyCode);
        var skuRows = units.GroupBy(u => (u.Sku.Code, u.Platform)).Select(gr =>
        {
            var a = Sum(pf, gr, Cur); var b = Sum(pf, gr, Next);
            var s = gr.First().Sku;
            var (status, tone, prio) = SkuStatus.Classify(a.Profit, b.Profit);
            var change = SkuStatus.ChangeRate(a.Profit, b.Profit);
            var margin = a.Revenue == 0 ? 0 : a.Profit / a.Revenue;
            var feeUp = a.PlatformFees == 0 ? 0 : b.PlatformFees / a.PlatformFees - 1;
            var reasons = new List<string>();
            if (b.Profit <= 0) reasons.Add("Nguy cơ thua lỗ");
            if (change <= -0.10) reasons.Add("Lợi nhuận giảm mạnh");
            if (margin < f.MarginAlert) reasons.Add($"Biên LN thấp (<{f.MarginAlert:P0})");
            if (feeUp >= 0.15) reasons.Add("Phí sàn tăng cao");
            if (a.Revenue >= 0.1 * Math.Max(1, cur.Revenue) && margin < 0.15) reasons.Add("Doanh thu cao nhưng lợi nhuận thấp");
            return new
            {
                sku = s.Code, name = s.Name, industry = s.Industry, platform = gr.Key.Platform,
                shops = gr.Where(u => u.Shop is not null).Select(u => new { code = shopCode(u.Shop!), name = u.Shop!.Name }).DistinctBy(x => x.code).ToList(),
                qty = gr.Sum(u => u.Qty) * k, revenue = a.Revenue * k, totalCost = a.TotalCost * k, profit = a.Profit * k, margin,
                profitAfter = b.Profit * k, change, status, tone, priority = prio, reasons,
            };
        }).OrderBy(r => r.priority).ThenBy(r => r.change).ThenByDescending(r => r.revenue).ToList();

        // ---- Tác động chính sách ----
        var impacts = Platforms.All.Where(p => pf.HasChange(p) && (!Platforms.IsValid(f.Platform) || f.Platform == p)).Select(p =>
        {
            var pu = units.Where(u => u.Platform == p).ToList();
            var a = Sum(pf, pu, Cur); var b = Sum(pf, pu, Next);
            var hit = pu.Where(u => UnitProfit(pf, u.Sku, p, Next, u.Price) < UnitProfit(pf, u.Sku, p, Cur, u.Price)).ToList();
            var docs = pf.Docs.Where(d => d.Platform == p && d.Status == PolicyStatus.Upcoming).OrderBy(d => d.Effective).ToList();
            return new
            {
                platform = p, effective = pf.Policy(p).Effective,
                policies = docs.Select(d => new { d.Code, d.Title, d.Change, d.Effective }),
                affectedShops = hit.Where(u => u.Shop is not null).Select(u => shopCode(u.Shop!)).Distinct().Order().ToList(),
                affectedSkus = hit.Select(u => u.Sku.Code).Distinct().Count(),
                feesBefore = a.PlatformFees * k, feesAfter = b.PlatformFees * k,
                profitBefore = a.Profit * k, profitAfter = b.Profit * k,
            };
        }).ToList();

        // ---- Chính sách mới nhất ----
        var latest = pf.Docs.OrderByDescending(d => d.Announced ?? DateOnly.FromDateTime(d.CreatedAt)).ThenByDescending(d => d.Id).Take(6)
            .Select(d => new
            {
                d.Code, d.Title, d.Platform, updated = d.Announced ?? DateOnly.FromDateTime(d.CreatedAt), d.Effective, d.Status, d.Change,
                sourceUrl = d.SourceUrl,
            });

        return new
        {
            filter = new { f.Period, days, f.From, f.To, f.Platform, shopIds = f.ShopIds ?? [], f.Industry },
            basis = $"Ước tính {days:0} ngày = baseline tháng gần nhất × {k:0.##}" + (share is > 0 and < 0.999 ? "; lịch sử quy đổi theo tỷ trọng doanh thu của bộ lọc." : "."),
            kpi = new
            {
                revenue = cur.Revenue * k, totalCost = totalCost * k, profit = cur.Profit * k,
                margin = cur.Revenue == 0 ? 0 : cur.Profit / cur.Revenue,
                platformFees = cur.PlatformFees * k, profitAfterPolicy = next.Profit * k,
                revenueChange = revG, totalCostChange = costG, profitChange = proG, marginChange = marginD,
                platformFeesChange = cur.PlatformFees == 0 ? (double?)null : next.PlatformFees / cur.PlatformFees - 1,
                profitAfterPolicyChange = cur.Profit == 0 ? (double?)null : (next.Profit - cur.Profit) / Math.Abs(cur.Profit),
                share = all.Revenue == 0 ? 0 : cur.Revenue / all.Revenue,
                totalSkus = units.Select(u => u.Sku.Code).Distinct().Count(),
            },
            timeline = new
            {
                months = chartMonths,
                revenue = chartMonths.Select(m => Hist(m, s => s.Revenue)),
                profit = chartMonths.Select(m => Hist(m, s => s.Profit)),
            },
            byPlatform = Platforms.All.Select(p =>
            {
                var a = Sum(pf, units.Where(u => u.Platform == p), Cur);
                return new { platform = p, revenue = a.Revenue * k, profit = a.Profit * k, margin = a.Revenue == 0 ? 0 : a.Profit / a.Revenue };
            }),
            costStructure = new
            {
                total = totalCost * k,
                items = costItems.Select(x => new { x.Key, x.Label, value = x.Value * k, share = totalCost == 0 ? 0 : x.Value / totalCost }),
                largest = costItems.Count == 0 ? null : costItems[0].Label,
            },
            policyImpact = impacts,
            skuPerformance = skuRows,
            latestPolicies = latest,
        };
    }
}
