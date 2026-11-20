using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Thông báo hiển thị cho người bán. Type: "policy" (chính sách mới) hoặc "profit" (rủi ro LN).</summary>
public sealed record Alert(string Id, string Type, string Platform, string Title, string Body, string? Sku, DateOnly? Effective, bool Read = false);

/// <summary>
/// Bước 8 (Policy Change Alert) + Profit Alert: sinh thông báo từ dữ liệu hiện tại.
/// Thông báo được tính lại mỗi lần đọc nên luôn khớp với dữ liệu mới nhất; trạng thái "đã đọc" lưu ở DB.
/// </summary>
public static class AlertBuilder
{
    /// <summary>Ngưỡng LN/đơn giảm được coi là rủi ro cao.</summary>
    public const double HighRiskDrop = 0.3;
    public const int MaxProfitAlerts = 5;

    public static List<Alert> Build(Portfolio pf)
    {
        var list = pf.Docs.Where(d => d.Status == PolicyStatus.Upcoming)
            .Select(d => new Alert(d.Code, "policy", d.Platform, $"{Platforms.Names[d.Platform]}: {d.Title}",
                $"{d.Change} · Hiệu lực {Fmt.Date(d.Effective)}. Yêu cầu cập nhật phân tích tác động.", null, d.Effective))
            .ToList();

        var risky = ImpactAnalyzer.Rows(pf)
            .Where(r => r.Next.Profit < 0 || (r.Current.Profit > 0 && -r.Delta / r.Current.Profit >= HighRiskDrop))
            .OrderBy(r => r.Monthly)
            .Take(MaxProfitAlerts);
        foreach (var r in risky)
            list.Add(new Alert($"A-{r.Sku}{r.Platform}", "profit", r.Platform, $"Cảnh báo lợi nhuận: {r.Name}",
                $"{Platforms.Names[r.Platform]}: LN/đơn {Fmt.Vnd(r.Current.Profit)} → {Fmt.Vnd(r.Next.Profit)}{(r.Next.Profit < 0 ? " (chuyển sang lỗ)" : "")}.",
                r.Sku, pf.Policy(r.Platform).Effective));
        return list;
    }
}
