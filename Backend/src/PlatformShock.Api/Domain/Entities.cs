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
    public string Role { get; set; } = Roles.User; // user / admin (System Admin)
    public string Name { get; set; } = "";
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Thông tin doanh nghiệp + trạng thái onboarding (Bước 1 – thông tin công ty).</summary>
public class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "ABC";       // tên viết tắt, dùng để sinh mã shop
    public string BusinessType { get; set; } = "";   // loại hình kinh doanh (bắt buộc chọn khi onboarding)
    public string TaxCode { get; set; } = "";
    public string Representative { get; set; } = ""; // người đại diện / phụ trách
    public string Phone { get; set; } = "";
    public string ContactEmail { get; set; } = "";
    public bool Connected { get; set; }             // (cũ) đã kết nối gian hàng – giữ để tương thích
    public bool Onboarded { get; set; }             // đã hoàn tất thiết lập
    public string? DataFile { get; set; }           // file dữ liệu gần nhất
    public DateTime? DataUpdatedAt { get; set; }
    public string Status { get; set; } = CompanyStatus.Active; // active / locked (Admin khóa)
    public string Plan { get; set; } = "Free";      // gói dịch vụ
    public DateOnly? PlanExpires { get; set; }
    public bool IsSystem { get; set; }              // tài khoản quản trị hệ thống (không phải doanh nghiệp)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<Industry> Industries { get; set; } = [];
    public List<Shop> Shops { get; set; } = [];
}

/// <summary>
/// Ngành hàng của doanh nghiệp. Mã (NGA, NGB...) là khóa của biểu phí hoa hồng theo ngành;
/// Category là danh mục cấp 1 chuẩn của sàn (VD "Vẻ đẹp") để tra phí trong thư viện chính sách.
/// </summary>
public class Industry
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
}

/// <summary>
/// Gian hàng trên một sàn. Mã shop tự sinh: mã công ty – mã sàn – số thứ tự (VD ABC-SHO-001).
/// Mỗi shop có file dữ liệu riêng (lưu bản gốc để xem / tải xuống / cập nhật / xóa).
/// </summary>
public class Shop
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string Platform { get; set; } = "";
    public int Seq { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = ShopTypes.Normal; // mall / normal
    public bool IsNew { get; set; }                      // shop mới / shop cũ
    public List<string> Industries { get; set; } = [];   // mã ngành
    public string? DataFileName { get; set; }
    public byte[]? DataFile { get; set; }
    public int DataSkus { get; set; }
    public DateTime? DataUpdatedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public string CodeFor(string companyCode) => $"{companyCode}-{Platform}-{Seq:000}";
}

/// <summary>SKU theo gian hàng: cùng một sản phẩm nội bộ có thể bán ở nhiều shop với giá, tồn kho, mã trên sàn khác nhau.</summary>
public class ShopSku
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int ShopId { get; set; }
    public string SkuCode { get; set; } = "";
    public string PlatformSku { get; set; } = "";
    public double Price { get; set; }
    public int Stock { get; set; }
    public int Sold { get; set; }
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
    public string? SourceUrl { get; set; }        // đường dẫn thông báo chính thức của sàn
    public int? AdminPolicyId { get; set; }       // công bố từ kho chính sách của Admin
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Phí cố định / hoa hồng theo danh mục sản phẩm của sàn – dữ liệu DÙNG CHUNG toàn hệ thống (Admin cập nhật).
/// Level 1 = danh mục cấp 1 (khoảng phí); Path chi tiết tới cấp 3 (VD "Điện tử > Âm thanh > ... > Dàn âm thanh tại gia").
/// Status: current (đang áp dụng) / upcoming (đã công bố, chưa hiệu lực).
/// </summary>
public class CategoryFee
{
    public int Id { get; set; }
    public string Platform { get; set; } = "";
    public string ShopType { get; set; } = ShopTypes.Normal;
    public string Code { get; set; } = "";          // mã danh mục của sàn (VD 11424)
    public int Level { get; set; } = 1;
    public string Level1 { get; set; } = "";        // danh mục cấp 1 chuẩn
    public string Path { get; set; } = "";          // đường dẫn đầy đủ tới danh mục
    public double MinRate { get; set; }
    public double MaxRate { get; set; }
    public DateOnly? Effective { get; set; }
    public string Status { get; set; } = "current";
    public string Note { get; set; } = "";
}

/// <summary>
/// Trạng thái Tính giá của một SKU tại một shop theo một chính sách (cur = hiện tại, next = sắp diễn ra):
/// tùy chọn phí, đã xác nhận (khóa) hay chưa, LN sau thay đổi được lưu khi xác nhận, đề xuất giá (giao diện 2),
/// hoặc dữ liệu mô phỏng được chốt từ trang Mô phỏng (Source = sim).
/// </summary>
public class PricingEntry
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int ShopId { get; set; }
    public string SkuCode { get; set; } = "";
    public string Which { get; set; } = "next";
    public double AffiliatePct { get; set; }
    public bool VoucherOn { get; set; }
    public bool Confirmed { get; set; }
    public double? ProfitBefore { get; set; }
    public double? ProfitAfter { get; set; }
    public double? TargetPct { get; set; }
    public double? SuggestedPrice { get; set; }
    public string Source { get; set; } = "calc";   // calc / sim
    public string? SimJson { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class Roles
{
    public const string User = "user";
    public const string Admin = "admin";
}

/// <summary>
/// Kho chính sách hệ thống do System Admin quản lý (Trang 2 – Quản lý chính sách):
/// tải tài liệu → AI trích xuất & đối chiếu với phiên bản hiện hành cùng sàn + nhóm → Admin xác minh → công bố
/// (cập nhật biểu phí + thư viện của mọi doanh nghiệp). Mỗi lần cập nhật là một phiên bản mới (PreviousId).
/// </summary>
public class AdminPolicy
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Platform { get; set; } = "";
    public string Group { get; set; } = "";
    public string Name { get; set; } = "";
    public string? FileName { get; set; }
    public byte[]? File { get; set; }
    public string Text { get; set; } = "";            // nội dung (AI trích xuất từ file hoặc Admin dán)
    public DateOnly? Announced { get; set; }           // ngày sàn công bố
    public DateOnly? Effective { get; set; }           // ngày bắt đầu áp dụng
    public string? SourceUrl { get; set; }             // nguồn tài liệu chính thức
    public string Status { get; set; } = AdminPolicyStatus.Draft;
    public int Version { get; set; } = 1;
    public int? PreviousId { get; set; }
    public string Analysis { get; set; } = "[]";       // JSON: bảng đối chiếu AI (đã chỉnh sửa nếu có)
    public bool InsufficientData { get; set; }         // chưa có bản cũ để đối chiếu
    public double Confidence { get; set; }
    public string? FeeType { get; set; }
    public string? Category { get; set; }              // danh mục cấp 1 áp dụng (null = tất cả)
    public double? OldValue { get; set; }
    public double? NewValue { get; set; }
    public string? RejectReason { get; set; }
    public int AppliedCompanies { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PublishedAt { get; set; }
}

public static class AdminPolicyStatus
{
    public const string Draft = "draft";         // chờ xác minh / bản nháp
    public const string Published = "published"; // đã công bố (hiện hành / sắp hiệu lực / hết hiệu lực tính theo ngày)
    public const string Rejected = "rejected";   // từ chối (sai nguồn / không hợp lệ)
    public const string Stopped = "stopped";     // ngừng áp dụng
}

/// <summary>Yêu cầu hỗ trợ người dùng gửi Admin (Trang 3 – mục 3.4).</summary>
public class SupportRequest
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int UserId { get; set; }
    public string Category { get; set; } = "account"; // account / data / calc / policy / feature
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Status { get; set; } = "new";        // new / processing / forwarded / resolved / closed
    public string? Department { get; set; }
    public string? Response { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Nhật ký thao tác quản trị (Trang 4) – ai, lúc nào, làm gì, phân hệ, dữ liệu trước/sau, kết quả, lý do.</summary>
public class AdminLog
{
    public int Id { get; set; }
    public int? ActorId { get; set; }
    public string ActorName { get; set; } = "";
    public string Action { get; set; } = "";
    public string Module { get; set; } = "";     // auth / policy / company / support / system
    public string Target { get; set; } = "";
    public string Status { get; set; } = "success";
    public string? Before { get; set; }
    public string? After { get; set; }
    public string? Reason { get; set; }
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
