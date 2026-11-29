using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Một cột phí trong bảng Tính giá. Kind: pct (% giá bán), fixed (đ/đơn), option (người dùng chọn).</summary>
public sealed record PricingColumn(string Key, string Label, string Kind, string Source);

/// <summary>Tùy chọn người dùng cho một SKU: Affiliate/KOC (%), có tham gia Voucher Xtra/Extra không.</summary>
public sealed record PricingOptions(double AffiliatePct = 0, bool VoucherOn = false);

/// <summary>Phí từng khoản trên MỘT đơn (1 sản phẩm/đơn) + tổng, chia phần % giá bán và phần cố định.</summary>
public sealed record PricingFees(Dictionary<string, double> Lines, double Total, double PctRate, double FixedPart);

/// <summary>
/// Công cụ Tính giá (FixEssueWeb – NỘI DUNG: TÍNH GIÁ). Các khoản phí theo từng sàn:
///  TikTok Shop: phí giao dịch (chính sách) · hoa hồng theo ngành · phí xử lý đơn 3.000đ · Affiliate · Voucher Extra MIN(DT×5%; 50.000đ) · GTGT 1% · TNCN 0,5%.
///  Shopee: phí xử lý giao dịch (6%) · phí cố định theo ngành & loại shop · phí hạ tầng (chính sách, 3.000đ) · Affiliate · Voucher Xtra MIN(DT×5,5%; 50.000đ)
///          · PiShip 2.700đ · GTGT 1% · TNCN 0,5%.
///  Lazada: phí xử lý đơn hàng (chính sách) · phí cố định theo ngành & loại shop · phí hạ tầng (chính sách).
/// LN sau thay đổi = LN hiện tại − tổng phí phát sinh thêm + tổng phí được giảm = LN hiện tại − (phí mới − phí hiện tại).
/// Giá đề xuất = (LN mục tiêu + tổng chi phí cố định) / (1 − tổng tỷ lệ phí theo giá bán); LN mục tiêu = LN thay đổi × (1 + tỷ lệ mong muốn).
/// </summary>
public static class PricingEngine
{
    public const double Vat = 0.01, Pit = 0.005;
    public const double TikTokOrderFee = 3000, ShopeePiShip = 2700, VoucherCap = 50_000;
    public static double VoucherRate(string platform) => platform == Platforms.Shopee ? 0.055 : 0.05;

    public static IReadOnlyList<PricingColumn> Columns(string platform) => platform switch
    {
        Platforms.Shopee =>
        [
            new("trans", "Phí xử lý giao dịch", "pct", "Chính sách Shopee"),
            new("commission", "Phí cố định (hoa hồng sàn)", "pct", "Theo ngành hàng & loại shop (Thường/Mall)"),
            new("infra", "Phí hạ tầng", "fixed", "Chính sách Shopee (đ/đơn)"),
            new("affiliate", "Affiliate / KOC", "option", "Mặc định 0%, người dùng sửa"),
            new("voucher", "Voucher Xtra", "option", "5,5%/sản phẩm, tối đa 50.000đ – chọn Có/Không"),
            new("piship", "PiShip", "fixed", "2.700đ/đơn"),
            new("vat", "Thuế GTGT", "pct", "1% doanh thu (giả định mô hình)"),
            new("pit", "Thuế TNCN", "pct", "0,5% doanh thu (giả định mô hình)"),
        ],
        Platforms.TikTok =>
        [
            new("trans", "Phí giao dịch", "pct", "Chính sách sàn"),
            new("commission", "Phí hoa hồng sàn", "pct", "Theo ngành hàng"),
            new("order", "Phí xử lý đơn hàng", "fixed", "Mặc định 3.000đ/đơn"),
            new("affiliate", "Affiliate / KOC", "option", "Mặc định 0%, người dùng sửa"),
            new("voucher", "Voucher Extra", "option", "MIN(DT × 5%; 50.000đ) – chọn Có/Không"),
            new("vat", "Thuế GTGT", "pct", "1% doanh thu (giả định mô hình)"),
            new("pit", "Thuế TNCN", "pct", "0,5% doanh thu (giả định mô hình)"),
        ],
        _ =>
        [
            new("trans", "Phí xử lý đơn hàng", "pct", "Chính sách Lazada"),
            new("commission", "Phí cố định", "pct", "Theo ngành hàng & loại shop"),
            new("infra", "Phí hạ tầng", "fixed", "Chính sách Lazada (đ/đơn)"),
        ],
    };

    /// <summary>Tỷ lệ phí cố định/hoa hồng: theo biểu phí của ngành; shop Mall cộng chênh lệch Mall – thường của danh mục.</summary>
    public static double CommissionRate(FeeSet fee, string industry, bool mall, double mallPremium) =>
        fee.CommissionFor(industry) + (mall ? mallPremium : 0);

    public static PricingFees Fees(string platform, double price, FeeSet fee, string industry, bool mall, double mallPremium, PricingOptions o)
    {
        var commission = CommissionRate(fee, industry, mall, mallPremium);
        var lines = new Dictionary<string, double>();
        double pctRate = fee.Payment + commission, fixedPart = 0;
        lines["trans"] = price * fee.Payment;
        lines["commission"] = price * commission;
        if (platform == Platforms.Lazada)
        {
            lines["infra"] = fee.Fixed; fixedPart += fee.Fixed;
        }
        else
        {
            var perOrder = platform == Platforms.Shopee ? fee.Fixed : TikTokOrderFee;
            lines[platform == Platforms.Shopee ? "infra" : "order"] = perOrder; fixedPart += perOrder;
            lines["affiliate"] = price * o.AffiliatePct; pctRate += o.AffiliatePct;
            var vr = VoucherRate(platform);
            lines["voucher"] = o.VoucherOn ? Math.Min(price * vr, VoucherCap) : 0;
            if (o.VoucherOn) pctRate += vr; // ponytail: giá đề xuất coi Voucher Xtra là % (bỏ qua trần 50.000đ)
            if (platform == Platforms.Shopee) { lines["piship"] = ShopeePiShip; fixedPart += ShopeePiShip; }
            lines["vat"] = price * Vat; lines["pit"] = price * Pit; pctRate += Vat + Pit;
        }
        return new PricingFees(lines, lines.Values.Sum(), pctRate, fixedPart);
    }

    /// <summary>Chi phí không phụ thuộc phí sàn trên mỗi đơn (giá vốn, đóng gói, vận chuyển, quảng cáo, voucher của shop).</summary>
    public static double OwnCost(Sku s, string platform) =>
        s.Cost + s.Pack + s.Ship + s.Ads * Platforms.AdsFactor[platform] + s.Voucher;

    public sealed record Result(PricingFees Base, PricingFees New, double ProfitBefore, double ProfitAfter);

    /// <summary>LN hiện tại theo biểu phí hiện hành (không tùy chọn); LN sau thay đổi theo biểu phí chọn + tùy chọn.</summary>
    public static Result Compute(string platform, Sku s, double price, PlatformPolicy pol, string which, bool mall, double mallPremium, PricingOptions o)
    {
        var baseFees = Fees(platform, price, pol.Current, s.Industry, mall, mallPremium, new PricingOptions());
        var newFees = Fees(platform, price, pol.For(which), s.Industry, mall, mallPremium, o);
        var before = price - OwnCost(s, platform) - baseFees.Total;
        var after = before - (newFees.Total - baseFees.Total);   // − phí phát sinh thêm + phí được giảm
        return new Result(baseFees, newFees, before, after);
    }

    /// <summary>Giao diện 2: LN mục tiêu và giá bán đề xuất. Null nếu tổng tỷ lệ phí ≥ 100%.</summary>
    public static (double Target, double? Price) Suggest(double profitAfter, double targetPct, double ownCost, PricingFees fees)
    {
        var target = profitAfter * (1 + targetPct);
        var d = 1 - fees.PctRate;
        return (target, d > 0 ? (target + ownCost + fees.FixedPart) / d : null);
    }
}
