using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Import;

/// <summary>Kết quả chuẩn hóa một file dữ liệu kinh doanh.</summary>
public sealed record ImportResult(
    int RowsRead,
    List<Sku> Skus,
    List<ColumnMapping> Mapping,
    List<string> Warnings,
    List<string> MissingRequired)
{
    /// <summary>Mã sản phẩm trên sàn (nếu file có cột), theo mã SKU nội bộ.</summary>
    public Dictionary<string, string> PlatformSkus { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Cột trên file của sàn → trường chuẩn của hệ thống.</summary>
public sealed record ColumnMapping(string SourceColumn, string Field);

/// <summary>
/// Bước 4 – Nhập & CHUẨN HÓA dữ liệu đa sàn. Mỗi sàn đặt tên cột khác nhau
/// (VD "Mã SKU" / "Seller SKU" / "SKU người bán"), bộ alias dưới đây đưa về một cấu trúc chung.
/// Nhiều dòng cùng SKU (mỗi sàn/shop một dòng) được gộp: sản lượng cộng theo sàn.
/// </summary>
public static class SkuImporter
{
    /// <summary>Trường chuẩn → các tên cột hay gặp (so khớp sau khi bỏ dấu, khoảng trắng, gạch dưới).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Aliases = new Dictionary<string, string[]>
    {
        ["platform"] = ["platform", "san", "kenh", "channel", "marketplace"],
        ["shop_code"] = ["shop_code", "ma shop", "shop", "shop id", "gian hang"],
        ["sku"] = ["sku", "ma sku", "seller sku", "sku nguoi ban", "ma san pham", "product sku"],
        ["ma_tren_san"] = ["ma_tren_san", "ma tren san", "platform sku", "platform_sku", "item id", "product id"],
        ["ten_san_pham"] = ["ten_san_pham", "ten san pham", "product name", "ten", "name"],
        ["nganh"] = ["nganh", "nganh hang", "category", "industry"],
        ["gia_ban"] = ["gia_ban", "gia ban", "gia uu dai", "special price", "price", "selling price"],
        ["gia_von"] = ["gia_von", "gia von", "cost", "cogs", "gia nhap"],
        ["phi_van_chuyen"] = ["phi_van_chuyen", "phi van chuyen", "shipping fee", "ship"],
        ["chi_phi_dong_goi"] = ["chi_phi_dong_goi", "chi phi dong goi", "dong goi", "packaging"],
        ["chi_phi_quang_cao"] = ["chi_phi_quang_cao", "chi phi quang cao", "quang cao", "ads", "ads cost"],
        ["voucher"] = ["voucher", "khuyen mai", "promotion"],
        ["ton_kho"] = ["ton_kho", "ton kho", "stock", "inventory"],
        ["so_luong_nhap"] = ["so_luong_nhap", "so luong nhap", "inbound"],
        ["so_luong_ban"] = ["so_luong_ban", "so luong ban", "units sold", "da ban", "sold", "quantity sold"],
        ["ty_le_hoan"] = ["ty_le_hoan", "ty le hoan", "return rate"],
        ["ty_le_huy"] = ["ty_le_huy", "ty le huy", "cancel rate"],
    };

    /// <summary>Trường bắt buộc để tính lợi nhuận (thiếu → báo "dữ liệu chưa đủ").</summary>
    public static readonly string[] Required = ["sku", "gia_ban", "gia_von"];

    public static readonly string TemplateHeader =
        "platform,shop_code,sku,ten_san_pham,nganh,gia_ban,gia_von,phi_van_chuyen,chi_phi_dong_goi,chi_phi_quang_cao,voucher,ton_kho,so_luong_nhap,so_luong_ban,ty_le_hoan,ty_le_huy,ma_tren_san";

    /// <param name="industryNames">mã → tên ngành, để nhận diện cột "ngành" ghi bằng tên.</param>
    /// <param name="forcePlatform">file của một shop: mọi dòng tính cho sàn này (bỏ qua cột sàn).</param>
    /// <param name="fallbackIndustry">ngành mặc định khi không nhận diện được (VD ngành đầu tiên của shop).</param>
    public static ImportResult Import(List<string[]> table, int companyId, IReadOnlyCollection<string> industryCodes,
        IReadOnlyDictionary<string, string>? industryNames = null, string? forcePlatform = null, string? fallbackIndustry = null)
    {
        var warnings = new List<string>();
        if (table.Count < 2) return new ImportResult(0, [], [], ["File không có dòng dữ liệu."], [.. Required]);

        // 1) Nhận diện cột
        var header = table[0];
        var col = new Dictionary<string, int>();
        var mapping = new List<ColumnMapping>();
        for (var i = 0; i < header.Length; i++)
        {
            var key = Key(header[i]);
            var field = Aliases.FirstOrDefault(a => !col.ContainsKey(a.Key) && a.Value.Any(x => Key(x) == key)).Key;
            if (field is null) continue;
            col[field] = i;
            mapping.Add(new ColumnMapping(header[i].Trim(), field));
        }
        var missing = Required.Where(r => !col.ContainsKey(r)).ToList();
        if (missing.Count > 0) return new ImportResult(table.Count - 1, [], mapping, [$"Thiếu cột bắt buộc: {string.Join(", ", missing)}."], missing);

        string Get(string[] row, string field) => col.TryGetValue(field, out var i) && i < row.Length ? row[i].Trim() : "";
        double Num(string[] row, string field) => ParseNumber(Get(row, field));

        // 2) Đọc từng dòng, gộp theo SKU
        var byCode = new Dictionary<string, Sku>(StringComparer.OrdinalIgnoreCase);
        var platformSkus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var r = 1; r < table.Count; r++)
        {
            var row = table[r];
            var code = Get(row, "sku");
            if (code.Length == 0) { warnings.Add($"Dòng {r + 1}: thiếu mã SKU – bỏ qua."); continue; }
            var price = Num(row, "gia_ban");
            var cost = Num(row, "gia_von");
            if (!(price > 0)) { warnings.Add($"Dòng {r + 1} ({code}): giá bán không hợp lệ – bỏ qua."); continue; }
            if (double.IsNaN(cost) || cost < 0) { warnings.Add($"Dòng {r + 1} ({code}): thiếu giá vốn – dữ liệu chưa đủ để tính lợi nhuận, bỏ qua."); continue; }

            var shopCode = Get(row, "shop_code").Split('-');
            var platform = forcePlatform
                           ?? Platforms.Normalize(Get(row, "platform"))
                           ?? Platforms.Normalize(shopCode.Length >= 4 ? shopCode[2] : shopCode.ElementAtOrDefault(1)); // ABC-NGB-SHO-001 hoặc ABC-SHO-001
            if (Get(row, "ma_tren_san") is { Length: > 0 } psku) platformSkus.TryAdd(code, psku);
            var sold = (int)Math.Max(0, Zero(Num(row, "so_luong_ban")));
            if (!byCode.TryGetValue(code, out var sku))
            {
                sku = new Sku
                {
                    CompanyId = companyId,
                    Code = code,
                    Name = Get(row, "ten_san_pham") is { Length: > 0 } n ? n : code,
                    Industry = DetectIndustry(Get(row, "nganh"), Get(row, "shop_code"), code, industryCodes, industryNames, fallbackIndustry),
                    Price = price,
                    Cost = cost,
                    Ship = Zero(Num(row, "phi_van_chuyen")),
                    Pack = Zero(Num(row, "chi_phi_dong_goi")),
                    Ads = Zero(Num(row, "chi_phi_quang_cao")),
                    Voucher = Zero(Num(row, "voucher")),
                    Stock = (int)Zero(Num(row, "ton_kho")),
                    Inbound = (int)Zero(Num(row, "so_luong_nhap")),
                    ReturnRate = Rate(Num(row, "ty_le_hoan")),
                    CancelRate = Rate(Num(row, "ty_le_huy")),
                    Sold = Platforms.All.ToDictionary(p => p, _ => 0),
                };
                byCode[code] = sku;
            }
            if (platform is null)
            {
                if (sold > 0) warnings.Add($"Dòng {r + 1} ({code}): không nhận diện được sàn – sản lượng không được tính.");
                continue;
            }
            sku.Sold[platform] += sold;
        }
        return new ImportResult(table.Count - 1, [.. byCode.Values], mapping, warnings, []) { PlatformSkus = platformSkus };
    }

    /// <summary>
    /// Ngành: cột "nganh" (mã hoặc tên) → phần ngành trong mã shop (ABC-NGB-SHO-001) → tiền tố SKU (NGB-...)
    /// → ngành mặc định của shop → ngành đầu tiên.
    /// </summary>
    static string DetectIndustry(string nganh, string shopCode, string sku, IReadOnlyCollection<string> codes,
        IReadOnlyDictionary<string, string>? names, string? fallback)
    {
        foreach (var candidate in new[] { nganh, shopCode.Split('-').ElementAtOrDefault(1) ?? "", sku.Split('-')[0] })
        {
            var hit = codes.FirstOrDefault(c => c.Equals(candidate.Trim(), StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        if (names is not null && nganh.Length > 0 &&
            names.FirstOrDefault(kv => kv.Value.Equals(nganh.Trim(), StringComparison.OrdinalIgnoreCase)).Key is { } byName)
            return byName;
        return fallback is not null && codes.Contains(fallback) ? fallback : codes.FirstOrDefault() ?? "NGA";
    }

    static double Zero(double v) => double.IsNaN(v) ? 0 : v;

    /// <summary>Tỷ lệ có thể ghi 0.03, 3% hoặc 3 → chuẩn về 0.03.</summary>
    static double Rate(double v) => double.IsNaN(v) ? 0 : v > 1 ? v / 100 : v;

    /// <summary>"200.000đ" / "200,000" / "12,5" / "3%" → số. Trả NaN nếu trống/không đọc được.</summary>
    public static double ParseNumber(string raw)
    {
        var s = raw.Replace("đ", "").Replace("VND", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "").Trim();
        if (s.Length == 0) return double.NaN;
        var pct = s.EndsWith('%');
        s = s.TrimEnd('%');
        if (Regex.IsMatch(s, @"^-?\d{1,3}([.,]\d{3})+$")) s = s.Replace(".", "").Replace(",", ""); // phân cách nghìn
        else s = s.Replace(',', '.');
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return double.NaN;
        return pct ? v / 100 : v;
    }

    /// <summary>Chuẩn hóa tên cột để so khớp: bỏ dấu, chữ thường, bỏ khoảng trắng/gạch dưới/ký tự đặc biệt.</summary>
    static string Key(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = ch == 'đ' ? 'd' : ch;
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }
}
