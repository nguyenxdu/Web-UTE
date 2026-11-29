using System.ComponentModel.DataAnnotations;
using PlatformShock.Api.Services.Analysis;

namespace PlatformShock.Api.Contracts;

// =====================================================================
// Request body của API. Validation bằng DataAnnotations (kiểm tra tự động
// bởi Minimal API validation – trả 400 ValidationProblem nếu sai).
// =====================================================================

// ---- Auth (M1) ----
public sealed record RegisterRequest(
    [property: Required, EmailAddress] string Email,
    [property: Required, MinLength(6, ErrorMessage = "Mật khẩu tối thiểu 6 ký tự")] string Password,
    [property: Required(ErrorMessage = "Vui lòng nhập tên doanh nghiệp"), MaxLength(200)] string CompanyName,
    [property: MaxLength(100)] string? Name = null);

public sealed record LoginRequest([property: Required, EmailAddress] string Email, [property: Required] string Password);

public sealed record VerifyPasswordRequest(string? Password);

public sealed record GoogleLoginRequest([property: Required] string IdToken, [property: MaxLength(200)] string? CompanyName = null);

// ---- Doanh nghiệp & onboarding (M2) ----
public sealed record CompanyUpdate(
    [property: Required(ErrorMessage = "Vui lòng nhập tên công ty / đơn vị kinh doanh"), MaxLength(200)] string Name,
    [property: Required(ErrorMessage = "Vui lòng nhập mã công ty"), RegularExpression("^[A-Za-z0-9]{1,6}$", ErrorMessage = "Mã công ty gồm 1–6 ký tự chữ/số")] string Code,
    [property: MaxLength(100)] string? BusinessType = null,
    [property: MaxLength(20)] string? TaxCode = null,
    [property: MaxLength(100)] string? Representative = null,
    [property: MaxLength(20), RegularExpression(@"^[0-9+ .()\-]*$", ErrorMessage = "Số điện thoại không hợp lệ")] string? Phone = null,
    [property: MaxLength(200), EmailAddress(ErrorMessage = "Email liên hệ không hợp lệ")] string? ContactEmail = null,
    string? Password = null);   // bắt buộc khi sửa từ trang Quản lý doanh nghiệp sau onboarding

public sealed record IndustryRequest(
    [property: Required, MaxLength(100)] string Name,
    [property: RegularExpression("^[A-Za-z0-9]{2,6}$", ErrorMessage = "Mã ngành gồm 2–6 ký tự chữ/số")] string? Code = null,
    [property: MaxLength(100)] string? Category = null);

/// <summary>Một gian hàng khi khai báo / sửa. Industries nhận mã ngành (NGA) hoặc tên ngành/danh mục (tạo mới nếu chưa có).</summary>
public sealed record ShopInput(
    [property: Required] string Platform,
    [property: MaxLength(120)] string? Name = null,
    string? Type = null,
    bool? IsNew = null,
    List<string>? Industries = null,
    int? Id = null);

/// <summary>Thay toàn bộ danh sách shop (bước Thông tin kinh doanh của onboarding).</summary>
public sealed record ShopsReplaceRequest([property: Required] List<ShopInput> Shops);

public sealed record OnboardingUpdate(bool? Connected = null, bool? Onboarded = null);

// ---- SKU (M3) ----
public sealed record SkuRequest(
    [property: Required, MaxLength(50)] string Code,
    [property: Required, MaxLength(200)] string Name,
    [property: Required] string Industry,
    [property: Range(1, 1e12, ErrorMessage = "Giá bán phải > 0")] double Price,
    [property: Range(0, 1e12)] double Cost,
    [property: Range(0, 1e12)] double Pack = 0,
    [property: Range(0, 1e12)] double Ship = 0,
    [property: Range(0, 1e12)] double Ads = 0,
    [property: Range(0, 1e12)] double Voucher = 0,
    [property: Range(0, int.MaxValue)] int Stock = 0,
    [property: Range(0, int.MaxValue)] int Inbound = 0,
    [property: Range(0, 1)] double ReturnRate = 0,
    [property: Range(0, 1)] double CancelRate = 0,
    Dictionary<string, int>? Sold = null);

/// <summary>Liên kết SKU nội bộ với listing trên một gian hàng (mã sản phẩm trên sàn, giá, tồn kho riêng của shop).</summary>
public sealed record SkuLinkRequest(
    int ShopId,
    [property: MaxLength(100)] string? PlatformSku = null,
    [property: Range(0, 1e12)] double? Price = null,
    [property: Range(0, int.MaxValue)] int? Stock = null,
    [property: Range(0, int.MaxValue)] int? Sold = null);

// ---- Tính giá ----
public sealed record PricingOptionUpdate([property: Range(0, 0.5, ErrorMessage = "Affiliate trong khoảng 0–50%")] double? AffiliatePct = null, bool? VoucherOn = null);

/// <summary>Sửa hàng loạt / xác nhận: Skus null = mọi SKU của shop. Không bao giờ ảnh hưởng SKU đã xác nhận.</summary>
public sealed record PricingBulkRequest(
    int ShopId, [property: Required, RegularExpression("^(cur|next)$")] string Which, List<string>? Skus = null,
    [property: Range(0, 0.5, ErrorMessage = "Affiliate trong khoảng 0–50%")] double? AffiliatePct = null, bool? VoucherOn = null);

public sealed record PricingTargetRequest([property: Range(-0.9, 10, ErrorMessage = "Tỷ lệ mong muốn trong khoảng −90%…+1000%")] double TargetPct);

/// <summary>Chốt kết quả mô phỏng cho một SKU → lưu vào trang Tính giá, trạng thái đã xác nhận (khóa).</summary>
public sealed record PricingFromSimRequest(
    int ShopId, [property: Required] string Sku, [property: Required, RegularExpression("^(cur|next)$")] string Which,
    [property: Range(-1e9, 1e9)] double Profit, [property: Range(0, 1e12)] double Price, [property: MaxLength(20_000)] string? SimJson = null);

// ---- Admin ----
/// <summary>Admin chỉnh sửa kết quả AI trước khi công bố. Analysis = bảng đối chiếu đã sửa (null = để AI phân tích lại).</summary>
public sealed record AdminPolicyEdit(
    [property: MaxLength(300)] string? Name = null, string? Platform = null, string? Group = null,
    DateOnly? Announced = null, DateOnly? Effective = null, [property: MaxLength(500)] string? SourceUrl = null,
    string? FeeType = null, string? Category = null, [property: Range(0, 1e9)] double? OldValue = null, [property: Range(0, 1e9)] double? NewValue = null,
    [property: MaxLength(50_000)] string? Text = null, List<Services.AnalysisRow>? Analysis = null, bool ClearFee = false);

public sealed record AdminReason([property: MaxLength(1000)] string? Reason = null);
public sealed record AdminStatusRequest([property: Required, RegularExpression("^(stopped|published)$")] string Status, [property: MaxLength(1000)] string? Reason = null);
public sealed record CompanyLockRequest(bool Locked, [property: MaxLength(1000)] string? Reason = null);
public sealed record CompanyPlanRequest([property: Required, RegularExpression("^(Free|Basic|Pro|Enterprise)$", ErrorMessage = "Gói: Free / Basic / Pro / Enterprise")] string Plan, DateOnly? Expires = null);

// ---- Hỗ trợ ----
public sealed record SupportCreate(
    [property: Required, RegularExpression("^(account|data|calc|policy|feature)$")] string Category,
    [property: Required(ErrorMessage = "Nhập tiêu đề"), MaxLength(200)] string Title,
    [property: Required(ErrorMessage = "Nhập nội dung"), MaxLength(5000)] string Content);

public sealed record SupportUpdate(
    [property: RegularExpression("^(new|processing|forwarded|resolved|closed)$")] string? Status = null,
    [property: MaxLength(5000)] string? Response = null, [property: MaxLength(100)] string? Department = null);

// ---- Chính sách (B6–B8) ----
public sealed record PolicyExtractRequest([property: Required, MinLength(10), MaxLength(50_000)] string Text);

/// <summary>Thay đổi phí đã được người dùng xác nhận → đưa vào biểu phí "Next" của sàn.</summary>
public sealed record PolicyCreateRequest(
    [property: Required] string Platform,
    [property: Required] string FeeType,
    [property: Range(0, 1e9)] double NewValue,
    DateOnly? Effective,
    string? Industry = null,
    [property: Range(0, 1e9)] double? OldValue = null,
    [property: MaxLength(300)] string? Title = null,
    [property: MaxLength(50_000)] string? SourceText = null);

public sealed record PlatformTermsUpdate(
    [property: MaxLength(500)] string? Shipping = null,
    [property: MaxLength(500)] string? Returns = null,
    [property: MaxLength(500)] string? Promo = null,
    [property: MaxLength(500)] string? AdsInfo = null);

// ---- Mô phỏng / đề xuất (B11–B13) ----
public sealed record SimulateRequest(
    [property: Required] string Sku,
    [property: Required] string Platform,
    [property: Range(-10, 0, ErrorMessage = "Độ co giãn phải trong [-10, 0]")] double? Elasticity = null,
    WhatIf? WhatIf = null);

public sealed record CustomRecommendationRequest(
    [property: Required] string Sku,
    [property: Required] string Platform,
    [property: Range(1, 5)] int ScenarioKey,
    [property: Range(-10, 0)] double? Elasticity = null,
    WhatIf? WhatIf = null);

public sealed record DecisionRequest([property: Required, RegularExpression("^(ok|no)$", ErrorMessage = "Status là 'ok' hoặc 'no'")] string Status);

// ---- Theo dõi & trợ lý (B14) ----
public sealed record TrackingUpdate([property: Range(-1e9, 1e9)] double? Actual, [property: Range(-1e9, 1e9)] double? Forecast = null);

public sealed record AskRequest([property: Required, MaxLength(1000)] string Question);
