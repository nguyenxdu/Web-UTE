using System.Globalization;
using System.Text.RegularExpressions;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Kết quả AI đọc hiểu văn bản chính sách – LUÔN cần người dùng xác nhận trước khi áp dụng.</summary>
public sealed record PolicyExtraction(
    string? Platform, string? FeeType, string Group, string? Industry,
    double? OldValue, double? NewValue, DateOnly? Effective, string Title,
    double Confidence, List<string> Missing, bool NeedsConfirmation = true);

/// <summary>
/// Bước 6 – "Khác biệt 1": AI tự đọc chính sách, biến văn bản thành tham số tính toán.
/// Trích xuất: sàn, loại phí, mức cũ → mới, ngành áp dụng, ngày hiệu lực.
/// ponytail: bộ trích xuất dựa trên luật/regex tiếng Việt, chạy offline; thay bằng LLM
/// (prompt trích xuất JSON có schema) khi có API – giữ nguyên contract PolicyExtraction.
/// </summary>
public static partial class PolicyExtractor
{
    public static PolicyExtraction Extract(string text, IReadOnlyDictionary<string, string>? industries = null)
    {
        var t = text.ToLowerInvariant();
        var missing = new List<string>();

        // Sàn: lấy tên sàn xuất hiện đầu tiên
        var platform = Platforms.All
            .Select(p => (p, i: IndexOfAny(t, p switch { Platforms.Shopee => ["shopee"], Platforms.TikTok => ["tiktok", "tik tok"], _ => ["lazada", "lazmall"] })))
            .Where(x => x.i >= 0).OrderBy(x => x.i).Select(x => x.p).FirstOrDefault();
        if (platform is null) missing.Add("platform");

        // Loại phí theo từ khóa
        string? feeType =
            Regex.IsMatch(t, @"phí (cố định|hoa hồng)|commission") ? FeeTypes.Commission :
            Regex.IsMatch(t, @"phí (thanh toán|xử lý giao dịch|giao dịch)|transaction fee|payment fee") ? FeeTypes.Payment :
            Regex.IsMatch(t, @"\d[\d.,]*\s*(đ|đồng|vnd)\s*/\s*đơn|phí hạ tầng") ? FeeTypes.Fixed :
            Regex.IsMatch(t, @"phí dịch vụ|service fee|phí chương trình") ? FeeTypes.Service : null;
        if (feeType is null) missing.Add("feeType");

        // Mức phí: ưu tiên mẫu "từ X% lên Y%" / "X% → Y%"; với phí cố định dùng số tiền
        double? oldV = null, newV = null;
        if (feeType == FeeTypes.Fixed)
        {
            var money = MoneyRx().Matches(t).Select(m => ParseNumber(m.Groups[1].Value)).ToList();
            if (money.Count >= 2) { oldV = money[0]; newV = money[1]; }
            else if (money.Count == 1) { oldV = 0; newV = money[0]; }
        }
        else
        {
            var pair = PctPairRx().Match(t);
            if (pair.Success) { oldV = ParseNumber(pair.Groups[1].Value) / 100; newV = ParseNumber(pair.Groups[2].Value) / 100; }
            else
            {
                var pcts = PctRx().Matches(t).Select(m => ParseNumber(m.Groups[1].Value) / 100).ToList();
                if (pcts.Count >= 2) { oldV = pcts[0]; newV = pcts[1]; }
                else if (pcts.Count == 1) newV = pcts[0];
            }
        }
        if (newV is null) missing.Add("newValue");
        if (oldV is null) missing.Add("oldValue");

        // Ngành: khớp tên ngành của doanh nghiệp (null = áp dụng tất cả)
        string? industry = null;
        if (industries is not null)
            industry = industries.FirstOrDefault(kv => t.Contains(kv.Value.ToLowerInvariant()) || Regex.IsMatch(t, $@"\b{kv.Key.ToLowerInvariant()}\b")).Key;

        // Ngày hiệu lực: dd/mm/yyyy (lấy ngày gần cụm "hiệu lực/áp dụng" nếu có, ngược lại ngày cuối cùng)
        DateOnly? eff = null;
        var dates = DateRx().Matches(t).Select(m => (m.Index, d: TryDate(m))).Where(x => x.d is not null).ToList();
        if (dates.Count > 0)
        {
            var anchor = IndexOfAny(t, ["hiệu lực", "áp dụng", "từ ngày", "bắt đầu"]);
            eff = anchor >= 0 ? dates.OrderBy(x => Math.Abs(x.Index - anchor)).First().d : dates[^1].d;
        }
        else missing.Add("effective");

        var title = feeType switch
        {
            FeeTypes.Commission => "Điều chỉnh phí cố định/hoa hồng",
            FeeTypes.Payment => "Điều chỉnh phí thanh toán",
            FeeTypes.Fixed => "Áp dụng phí cố định theo đơn",
            FeeTypes.Service => "Điều chỉnh phí dịch vụ",
            _ => "Thông báo chính sách",
        };
        if (industry is not null && industries is not null) title += $" ngành {industries[industry]}";

        // Độ tin cậy = tỉ lệ trường bắt buộc tìm được (5 trường)
        var confidence = Math.Round(1 - missing.Count / 5.0, 2);
        return new PolicyExtraction(platform, feeType, feeType is null ? PolicyGroups.Service : FeeTypes.GroupOf(feeType),
            industry, oldV, newV, eff, title, Math.Max(confidence, 0), missing);
    }

    static int IndexOfAny(string t, string[] keys) =>
        keys.Select(k => t.IndexOf(k, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(-1).Min();

    /// <summary>"3.000" → 3000, "12,5" → 12.5, "13" → 13.</summary>
    static double ParseNumber(string s)
    {
        s = s.Trim();
        if (Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})+$")) s = s.Replace(".", "");   // dấu chấm phân cách nghìn
        return double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);
    }

    static DateOnly? TryDate(Match m)
    {
        var y = m.Groups[3].Value;
        var year = y.Length == 2 ? 2000 + int.Parse(y) : int.Parse(y);
        try { return new DateOnly(year, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*%\s*(?:→|->|=>|lên|thành|sang|xuống|-)\s*(?:mức\s*)?(\d+(?:[.,]\d+)?)\s*%")]
    private static partial Regex PctPairRx();
    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*%")]
    private static partial Regex PctRx();
    [GeneratedRegex(@"(\d{1,3}(?:\.\d{3})+|\d+)\s*(?:đ|đồng|vnd)\b")]
    private static partial Regex MoneyRx();
    [GeneratedRegex(@"\b(\d{1,2})[/\-.](\d{1,2})[/\-.](\d{4}|\d{2})\b")]
    private static partial Regex DateRx();
}
