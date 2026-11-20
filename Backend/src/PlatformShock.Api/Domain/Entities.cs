namespace PlatformShock.Api.Domain;

// =====================================================================
// Entity lưu trong DB. Mỗi doanh nghiệp (Company) là một tenant riêng:
// mọi dữ liệu SKU, chính sách, đề xuất... đều gắn CompanyId.
// =====================================================================

/// <summary>Tài khoản đăng nhập (Bước 1 – M1).</summary>
public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string? PasswordHash { get; set; }     // null nếu chỉ đăng nhập Google
    public string? GoogleSubject { get; set; }    // "sub" trong Google ID token
    public string Name { get; set; } = "";
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Thông tin doanh nghiệp + trạng thái onboarding (Bước 2 – M2).</summary>
public class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "ABC";       // tên tắt, dùng để sinh mã shop
    public string Scale { get; set; } = "Doanh nghiệp vừa và nhỏ";
    public string TaxCode { get; set; } = "";
    public bool Connected { get; set; }             // đã kết nối gian hàng (MVP: file mẫu)
    public bool Onboarded { get; set; }             // đã hoàn tất thiết lập
    public string? DataFile { get; set; }           // file dữ liệu gần nhất
    public DateTime? DataUpdatedAt { get; set; }
    public List<Industry> Industries { get; set; } = [];
}

/// <summary>
/// Ngành hàng của doanh nghiệp, kèm số shop trên mỗi sàn.
/// VD: NGA – Thời trang: { SHO: 2, LAZ: 3, TTK: 1 }.
/// </summary>
public class Industry
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, int> ShopCounts { get; set; } = new();
}

/// <summary>
/// Sản phẩm đã chuẩn hóa (Bước 4 – M3). Các chi phí là "đồng/đơn".
/// Sold = số lượng bán tháng gần nhất trên từng sàn.
/// </summary>
public class Sku
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Code { get; set; } = "";        // mã SKU người bán
    public string Name { get; set; } = "";
    public string Industry { get; set; } = "";    // mã ngành (NGA, NGB...)
    public double Price { get; set; }             // giá bán
    public double Cost { get; set; }              // giá vốn
    public double Pack { get; set; }              // đóng gói
    public double Ship { get; set; }              // vận chuyển người bán chịu
    public double Ads { get; set; }               // quảng cáo / đơn (trước hệ số sàn)
    public double Voucher { get; set; }           // voucher / đơn
    public int Stock { get; set; }                // tồn kho
    public int Inbound { get; set; }              // số lượng nhập
    public double ReturnRate { get; set; }        // tỷ lệ hoàn (0–1)
    public double CancelRate { get; set; }        // tỷ lệ hủy (0–1)
    public Dictionary<string, int> Sold { get; set; } = new();

    public int SoldOn(string platform) => Sold.TryGetValue(platform, out var q) ? q : 0;
}

/// <summary>
/// Bộ tham số phí của một sàn tại một thời điểm.
/// Commission theo mã ngành; khóa "*" là mức mặc định cho ngành chưa khai báo.
/// Payment/Service là % trên giá bán (0–1), Fixed là đồng/đơn.
/// </summary>
public class FeeSet
{
    public Dictionary<string, double> Commission { get; set; } = new();
    public double Payment { get; set; }
    public double Service { get; set; }
    public double Fixed { get; set; }

    public double CommissionFor(string industry) =>
        Commission.TryGetValue(industry, out var r) ? r : Commission.GetValueOrDefault("*");

    /// <summary>Tổng % phí tính trên giá bán cho một ngành.</summary>
    public double PercentFor(string industry) => CommissionFor(industry) + Payment + Service;

    public FeeSet Clone() => new()
    {
        Commission = new Dictionary<string, double>(Commission),
        Payment = Payment,
        Service = Service,
        Fixed = Fixed,
    };
}

/// <summary>
/// Biểu phí của một sàn cho một doanh nghiệp: hiện tại (Current) và
/// chính sách mới đã công bố nhưng chưa hiệu lực (Next, null nếu không đổi).
/// Kèm các điều khoản dạng văn bản (vận chuyển, trả hàng, KM, QC).
/// </summary>
public class PlatformPolicy
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Platform { get; set; } = "";
    public FeeSet Current { get; set; } = new();
    public FeeSet? Next { get; set; }
    public DateOnly? Effective { get; set; }      // ngày Next có hiệu lực
    public DateOnly? Announced { get; set; }
    public string Shipping { get; set; } = "";
    public string Returns { get; set; } = "";
    public string Promo { get; set; } = "";
    public string AdsInfo { get; set; } = "";

    /// <summary>Biểu phí theo kịch bản: "next" trả Next nếu có, ngược lại Current.</summary>
    public FeeSet For(string which) => which == "next" && Next is not null ? Next : Current;
}

/// <summary>
/// Văn bản chính sách trong thư viện (Bước 6). Lưu cả bản cũ gần nhất và bản mới
/// để phân tích lịch sử (Policy History).
/// </summary>
public class PolicyDoc
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Code { get; set; } = "";        // VD: P-SHO-2611
    public string Platform { get; set; } = "";
    public string Title { get; set; } = "";
    public string Group { get; set; } = "";
    public string Industries { get; set; } = "Tất cả";
    public string Change { get; set; } = "";      // mô tả ngắn "10% → 13%"
    public DateOnly? Effective { get; set; }
    public DateOnly? Announced { get; set; }
    public string Status { get; set; } = PolicyStatus.Upcoming;

    // Tham số có cấu trúc (khi văn bản là thay đổi phí tính được)
    public string? FeeType { get; set; }
    public string? Industry { get; set; }         // null = áp dụng tất cả ngành
    public double? OldValue { get; set; }
    public double? NewValue { get; set; }
    public string? SourceText { get; set; }       // nội dung gốc để đối chiếu
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Quyết định của người bán với đề xuất AI (Bước 13): ok / no.</summary>
public class RecommendationDecision
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string RecommendationId { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime DecidedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Đề xuất người bán tự chọn từ màn mô phỏng.</summary>
public class CustomRecommendation
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string SkuCode { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Scenario { get; set; } = "";
    public double Price { get; set; }
    public double Profit { get; set; }            // LN/tháng dự kiến
    public double VsBase { get; set; }            // chênh lệch so với hiện tại
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Thông báo người dùng đã đọc (Bước 8).</summary>
public class AlertRead
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string AlertId { get; set; } = "";
}

/// <summary>Tin nhắn với trợ lý AI.</summary>
public class ChatMessage
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public bool FromUser { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Nhật ký thao tác (Lịch sử hoạt động).</summary>
public class ActivityLog
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Doanh thu & lợi nhuận theo tháng theo sàn (triệu đồng) – dashboard 6 tháng.</summary>
public class MonthlyStat
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int Order { get; set; }                // thứ tự tháng để sắp xếp
    public string Month { get; set; } = "";       // nhãn hiển thị, VD "T11"
    public string Platform { get; set; } = "";
    public double Revenue { get; set; }
    public double Profit { get; set; }
}

/// <summary>Theo dõi hiệu quả (Bước 14): lợi nhuận dự báo vs thực tế theo tuần (triệu đồng).</summary>
public class TrackingPoint
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int Week { get; set; }
    public double Forecast { get; set; }
    public double? Actual { get; set; }
}
