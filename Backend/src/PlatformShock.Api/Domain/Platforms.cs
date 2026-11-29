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

/// <summary>Loại hình kinh doanh (bước Thông tin công ty). Hộ kinh doanh/cá nhân chịu thuế khấu trừ 1% GTGT + 0,5% TNCN.</summary>
public static class BusinessTypes
{
    public const string Household = "Hộ kinh doanh / Cá nhân";
    public static readonly string[] All = [Household, "Công ty TNHH", "Công ty cổ phần", "Doanh nghiệp tư nhân"];
    public static bool IsHousehold(string? t) => t is null || t == Household || t.StartsWith("Hộ", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Loại gian hàng: Mall (Shopee Mall / TikTok Mall / LazMall) hoặc shop thường.</summary>
public static class ShopTypes
{
    public const string Mall = "mall";
    public const string Normal = "normal";
    public static bool IsValid(string? t) => t is Mall or Normal;
}

public static class CompanyStatus
{
    public const string Active = "active";
    public const string Locked = "locked";
}

/// <summary>
/// Danh mục ngành hàng cấp 1 chuẩn (theo bảng phí cố định của Shopee / TikTok Shop / Lazada).
/// Dùng làm lựa chọn "Ngành hàng" khi khai báo shop và để tra phí theo danh mục.
/// </summary>
public static class Categories
{
    public static readonly string[] Level1 =
    [
        "Vẻ đẹp", "Sức khỏe", "Thời trang, giày dép, túi xách", "Mẹ, em bé và các con", "Nhà cửa và sinh hoạt",
        "Thiết bị gia dụng", "Thực phẩm và đồ uống", "Chăm sóc thú cưng", "Thể thao và hoạt động ngoài trời",
        "Sách và văn phòng phẩm", "Điện thoại và máy tính bảng", "Máy tính xách tay và máy tính để bàn",
        "Phụ kiện điện thoại và máy tính", "Âm thanh", "Máy ảnh và máy bay không người lái", "Trò chơi và máy chơi game",
        "Các hạng mục khác",
    ];

    /// <summary>Đoán danh mục cấp 1 từ tên ngành tự đặt ("Mỹ phẩm" → "Vẻ đẹp").</summary>
    public static string Guess(string name)
    {
        var n = name.Trim().ToLowerInvariant();
        var exact = Level1.FirstOrDefault(c => c.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        (string Key, string Cat)[] map =
        [
            ("mỹ phẩm", "Vẻ đẹp"), ("làm đẹp", "Vẻ đẹp"), ("son", "Vẻ đẹp"), ("thời trang", "Thời trang, giày dép, túi xách"),
            ("giày", "Thời trang, giày dép, túi xách"), ("túi", "Thời trang, giày dép, túi xách"), ("mẹ", "Mẹ, em bé và các con"),
            ("bé", "Mẹ, em bé và các con"), ("nhà cửa", "Nhà cửa và sinh hoạt"), ("đời sống", "Nhà cửa và sinh hoạt"),
            ("gia dụng", "Thiết bị gia dụng"), ("thực phẩm", "Thực phẩm và đồ uống"), ("thú cưng", "Chăm sóc thú cưng"),
            ("thể thao", "Thể thao và hoạt động ngoài trời"), ("sách", "Sách và văn phòng phẩm"), ("điện thoại", "Điện thoại và máy tính bảng"),
            ("laptop", "Máy tính xách tay và máy tính để bàn"), ("điện tử", "Phụ kiện điện thoại và máy tính"), ("âm thanh", "Âm thanh"),
            ("máy ảnh", "Máy ảnh và máy bay không người lái"), ("game", "Trò chơi và máy chơi game"), ("sức khỏe", "Sức khỏe"),
        ];
        return map.FirstOrDefault(m => n.Contains(m.Key)).Cat ?? "Các hạng mục khác";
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
