namespace PlatformShock.Api.Domain;

/// <summary>
/// Danh mục 3 sàn TMĐT trong phạm vi MVP (Shopee, TikTok Shop, Lazada).
/// Mã ngắn (SHO/TTK/LAZ) khớp với frontend (data.js → PLATFORMS).
/// </summary>
public static class Platforms
{
    public const string Shopee = "SHO";
    public const string TikTok = "TTK";
    public const string Lazada = "LAZ";

    /// <summary>Thứ tự hiển thị chuẩn.</summary>
    public static readonly string[] All = [Shopee, TikTok, Lazada];

    public static readonly IReadOnlyDictionary<string, string> Names = new Dictionary<string, string>
    {
        [Shopee] = "Shopee",
        [TikTok] = "TikTok Shop",
        [Lazada] = "Lazada",
    };

    /// <summary>
    /// Hệ số chi phí quảng cáo theo sàn (TikTok thường tốn QC hơn).
    /// ponytail: hằng số mô phỏng, thay bằng dữ liệu QC thực tế theo sàn khi kết nối API.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, double> AdsFactor = new Dictionary<string, double>
    {
        [Shopee] = 1.0,
        [TikTok] = 1.6,
        [Lazada] = 0.8,
    };

    public static bool IsValid(string? p) => p is not null && Names.ContainsKey(p);

    /// <summary>Chuẩn hóa khóa sàn của dictionary từ client ("sho" → "SHO"), cộng dồn nếu trùng.</summary>
    public static Dictionary<string, int>? UpperKeys(Dictionary<string, int>? d) =>
        d?.GroupBy(kv => kv.Key.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));

    /// <summary>
    /// Chuẩn hóa tên sàn từ file của người bán ("Shopee", "tiktok shop", "LAZ"...) về mã chuẩn.
    /// Trả về null nếu không nhận diện được.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var t = raw.Trim().ToLowerInvariant();
        if (t.StartsWith("sho") || t.Contains("shopee")) return Shopee;
        if (t.StartsWith("tt") || t.Contains("tiktok") || t.Contains("tik tok")) return TikTok;
        if (t.StartsWith("laz")) return Lazada;
        return null;
    }
}

/// <summary>Các nhóm chính sách được theo dõi (Bước 6 trong flow).</summary>
public static class PolicyGroups
{
    public const string Commission = "Phí cố định/hoa hồng";
    public const string Payment = "Phí thanh toán";
    public const string Service = "Phí dịch vụ & chương trình";
    public const string Shipping = "Vận chuyển";
    public const string Returns = "Hoàn tiền & trả hàng";
    public const string Promo = "Điều kiện khuyến mãi";
    public const string Ads = "Quảng cáo & hỗ trợ";

    public static readonly string[] All = [Commission, Payment, Service, Shipping, Returns, Promo, Ads];
}

/// <summary>Trạng thái văn bản chính sách trong thư viện.</summary>
public static class PolicyStatus
{
    public const string Upcoming = "upcoming"; // đã công bố, chưa hiệu lực
    public const string Active = "active";     // đang hiệu lực
    public const string Expired = "expired";   // đã bị thay thế (giữ lại để phân tích lịch sử)
}

/// <summary>Loại phí có thể biến thành tham số tính toán.</summary>
public static class FeeTypes
{
    public const string Commission = "commission"; // % theo ngành
    public const string Payment = "payment";       // % trên giá bán
    public const string Service = "service";       // % trên giá bán
    public const string Fixed = "fixed";           // đồng/đơn

    public static readonly string[] All = [Commission, Payment, Service, Fixed];

    public static string GroupOf(string feeType) => feeType switch
    {
        Commission => PolicyGroups.Commission,
        Payment => PolicyGroups.Payment,
        _ => PolicyGroups.Service,
    };
}
