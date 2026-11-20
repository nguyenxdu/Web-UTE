namespace PlatformShock.Api.Services.Analysis;

/// <summary>Đề xuất AI cho một cặp SKU–sàn bị ảnh hưởng.</summary>
public sealed record Recommendation(string Id, string Sku, string Name, string Platform, int ScenarioKey, string Scenario, string Text, double Gain, double Profit);

/// <summary>
/// Bước 13 – AI đưa ra báo cáo và đề xuất.
/// Chọn các cặp SKU–sàn giảm LN nhiều nhất, chạy mô phỏng và lấy phương án tốt nhất.
/// AI chỉ hỗ trợ ra quyết định; người bán chấp nhận/từ chối/điều chỉnh.
/// </summary>
public static class RecommendationBuilder
{
    public const int Top = 5;

    public static List<Recommendation> Build(Portfolio pf)
    {
        return ImpactAnalyzer.Rows(pf)
            .Where(r => r.Delta < 0)
            .OrderBy(r => r.Monthly)
            .Take(Top)
            .Select(r =>
            {
                var sim = Simulator.Run(pf, pf.FindSku(r.Sku)!, r.Platform);
                var best = sim.Scenarios.First(x => x.Key == sim.BestKey);
                var keepPrice = sim.Scenarios[0]; // KB1: giữ nguyên = mốc "không làm gì"
                return new Recommendation($"R-{r.Sku}-{r.Platform}", r.Sku, r.Name, r.Platform, best.Key, best.Name, best.Description,
                    best.Profit - keepPrice.Profit, best.Profit);
            })
            .ToList();
    }

    /// <summary>Tóm tắt báo cáo (các gạch đầu dòng "AI tóm tắt").</summary>
    public static object Summary(Portfolio pf, List<Recommendation> recs)
    {
        var c = ImpactAnalyzer.Totals(pf, FeeEngine.Cur);
        var n = ImpactAnalyzer.Totals(pf, FeeEngine.Next);
        var rows = ImpactAnalyzer.Rows(pf);
        var affected = rows.Where(r => r.Delta < 0).Select(r => r.Sku).Distinct().Count();
        var gain = recs.Sum(r => r.Gain);
        var lines = new List<string>();
        foreach (var p in Domain.Platforms.All.Where(pf.HasChange))
        {
            var inds = pf.Skus.Select(s => s.Industry).Distinct().DefaultIfEmpty("*");
            var desc = string.Join("; ", inds.Select(i => $"{pf.IndustryName(i)}: {PolicyComparer.DescribeChange(pf, p, i)}").Distinct());
            lines.Add($"{Domain.Platforms.Names[p]} thay đổi từ {Fmt.Date(pf.Policy(p).Effective)} – {desc}.");
        }
        var drop = c.Profit - n.Profit;
        lines.Add($"{affected} SKU bị ảnh hưởng; giữ nguyên chiến lược sẽ làm LN giảm {(c.Profit == 0 ? "—" : Fmt.Pct(drop / c.Profit))} ({Fmt.Mil(drop)}/tháng).");
        lines.Add($"Áp dụng các đề xuất giúp phục hồi khoảng {Fmt.Mil(gain)}/tháng.");
        return new
        {
            upcomingPolicies = pf.Docs.Count(d => d.Status == Domain.PolicyStatus.Upcoming),
            profitDropIfNoAction = drop,
            recoveredByRecommendations = gain,
            affectedSkus = affected,
            lines,
        };
    }
}
