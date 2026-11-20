using System.Globalization;
using System.Text;
using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>
/// Trợ lý AI (AI Chat Assistant): trả lời câu hỏi về chính sách, chi phí, lợi nhuận, đề xuất.
/// Mọi con số lấy từ bộ tính toán xác định – không để mô hình ngôn ngữ "bịa" số.
/// ponytail: nhận diện ý định bằng từ khóa; thay bằng LLM + RAG trên thư viện chính sách
/// (gọi qua API, truyền số liệu đã tính sẵn làm ngữ cảnh) khi có ngân sách API.
/// </summary>
public static class Assistant
{
    public static readonly string[] Suggestions =
        ["Shopee thay đổi phí gì?", "SKU nào sẽ bị lỗ?", "Nên ưu tiên bán sàn nào?", "Tổng lợi nhuận thay đổi ra sao?", "Serum Vitamin C nên làm gì?"];

    public static string Answer(Portfolio pf, string question)
    {
        var t = question.ToLowerInvariant();
        var tPlain = StripDiacritics(t);
        if (pf.Skus.Count == 0)
            return "Chưa có dữ liệu sản phẩm. Hãy tải lên file Excel/CSV hoặc dùng dữ liệu mẫu ở bước Nhập dữ liệu.";

        // 1) SKU nào lỗ?
        if (t.Contains("lỗ") || t.Contains("thua"))
        {
            var loss = ImpactAnalyzer.Rows(pf).Where(r => r.Next.Profit < 0).ToList();
            return loss.Count == 0
                ? "Hiện không có SKU nào lỗ sau chính sách mới."
                : "Sau chính sách mới, các cặp SKU–sàn sẽ lỗ:\n" +
                  string.Join("\n", loss.Select(r => $"• {r.Name} trên {Platforms.Names[r.Platform]}: {Fmt.Vnd(r.Next.Profit)}/đơn")) +
                  "\nGợi ý: mở “Mô phỏng chiến lược” để thử tăng giá hoặc giảm voucher.";
        }

        // 2) Nên bán sàn nào?
        if (t.Contains("sàn nào") || t.Contains("nên bán") || t.Contains("ưu tiên"))
        {
            var rank = Allocator.Ranking(pf);
            return $"Theo lợi nhuận dự kiến sau chính sách mới, thứ tự ưu tiên: {string.Join(" → ", rank.Select(x => $"{Platforms.Names[x.Platform]} ({Fmt.Pct(x.Share, 0)})"))}.\nChi tiết từng SKU xem ở “Phân bổ đa sàn”.";
        }

        // 3) Hỏi về một SKU cụ thể (mã hoặc 2 từ đầu của tên)
        var sku = pf.Skus.FirstOrDefault(x => t.Contains(x.Code.ToLowerInvariant()) ||
            t.Contains(string.Join(' ', x.Name.ToLowerInvariant().Split(' ').Take(2))));
        if (sku is not null)
        {
            var best = Platforms.All.OrderByDescending(p => UnitProfit(pf, sku, p, Next)).First();
            var sim = Simulator.Run(pf, sku, best);
            var b = sim.Scenarios.First(x => x.Key == sim.BestKey);
            var lines = Platforms.All.Select(p => $"• {Platforms.Names[p]}: LN/đơn {Fmt.Vnd(UnitProfit(pf, sku, p, Cur))} → {Fmt.Vnd(UnitProfit(pf, sku, p, Next))}");
            return $"{sku.Name} ({sku.Code}):\n{string.Join("\n", lines)}\nSàn có LN/đơn cao nhất sau thay đổi: {Platforms.Names[best]}. Phương án tốt nhất: {b.Name} – LN dự kiến {Fmt.Mil(b.Profit)}/tháng.";
        }

        // 4) Thay đổi phí của sàn
        var namedPlatform = Platforms.All.FirstOrDefault(p => tPlain.Contains(StripDiacritics(Platforms.Names[p].ToLowerInvariant())) ||
                                                              (p == Platforms.TikTok && tPlain.Contains("tiktok")));
        if (namedPlatform is not null || t.Contains("phí") || t.Contains("chính sách"))
        {
            var targets = namedPlatform is null ? Platforms.All : [namedPlatform];
            var inds = pf.Skus.Select(s => s.Industry).Distinct().ToList();
            var sb = new StringBuilder();
            foreach (var p in targets)
            {
                var pol = pf.Policy(p);
                if (pol.Next is null) { sb.AppendLine($"{Platforms.Names[p]}: chưa có thay đổi."); continue; }
                sb.AppendLine($"{Platforms.Names[p]} thay đổi từ {Fmt.Date(pol.Effective)}:");
                foreach (var i in inds) sb.AppendLine($"• {pf.IndustryName(i)}: {PolicyComparer.DescribeChange(pf, p, i)}");
            }
            return sb.ToString().TrimEnd();
        }

        // 5) Tổng lợi nhuận
        if (t.Contains("lợi nhuận") || t.Contains("tổng") || t.Contains("doanh thu"))
        {
            var c = ImpactAnalyzer.Totals(pf, Cur);
            var n = ImpactAnalyzer.Totals(pf, Next);
            return $"Lợi nhuận tháng hiện tại: {Fmt.Mil(c.Profit)} (biên {Fmt.Pct(c.Revenue == 0 ? 0 : c.Profit / c.Revenue)}).\n" +
                   $"Nếu giữ nguyên chiến lược sau chính sách mới: {Fmt.Mil(n.Profit)} (giảm {Fmt.Mil(c.Profit - n.Profit)}).";
        }

        return "Mình có thể trả lời về: thay đổi phí của từng sàn, SKU nào sẽ lỗ, nên ưu tiên bán sàn nào, tổng lợi nhuận, hoặc một sản phẩm cụ thể (VD: “Serum Vitamin C”).\nLưu ý: số liệu là dữ liệu mô phỏng.";
    }

    static string StripDiacritics(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Replace('đ', 'd');
    }
}
