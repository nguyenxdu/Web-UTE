using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Cấu trúc chi phí – lợi nhuận trên MỘT đơn hàng.</summary>
public sealed record UnitBreakdown(double Price, double Cost, double Platform, double Ads, double Voucher, double Ops, double Profit)
{
    /// <summary>Biên lợi nhuận = LN / giá bán.</summary>
    public double Margin => Price == 0 ? 0 : Profit / Price;
}

/// <summary>Tùy chỉnh giả định khi mô phỏng (null = giữ nguyên dữ liệu SKU).</summary>
public sealed record CostOverride(double? Ads = null, double? Voucher = null, double ExtraPct = 0);

/// <summary>
/// Công thức tài chính XÁC ĐỊNH (không giao cho mô hình ngôn ngữ tự tính).
///   Phí sàn      = giá × (%hoa hồng ngành + %thanh toán + %dịch vụ [+ %phụ thu]) + phí cố định/đơn
///   Quảng cáo    = QC/đơn × hệ số sàn
///   Lợi nhuận    = giá − giá vốn − phí sàn − QC − voucher − (đóng gói + ship)
/// </summary>
public static class FeeEngine
{
    public const string Cur = "cur";
    public const string Next = "next";

    public static double FeePct(Portfolio pf, string platform, string industry, string which) =>
        pf.Policy(platform).For(which).PercentFor(industry);

    public static double FeeFixed(Portfolio pf, string platform, string which) =>
        pf.Policy(platform).For(which).Fixed;

    /// <summary>Chi phí không phụ thuộc giá bán trên mỗi đơn (giá vốn, đóng gói, ship, QC, voucher).</summary>
    public static double FlatCost(Sku s, string platform, CostOverride? o = null)
    {
        var ads = (o?.Ads ?? s.Ads) * Platforms.AdsFactor[platform];
        var voucher = o?.Voucher ?? s.Voucher;
        return s.Cost + s.Pack + s.Ship + ads + voucher;
    }

    public static UnitBreakdown Breakdown(Portfolio pf, Sku s, string platform, string which = Cur, double? price = null, CostOverride? o = null)
    {
        var p = price ?? s.Price;
        var platformFee = p * (FeePct(pf, platform, s.Industry, which) + (o?.ExtraPct ?? 0)) + FeeFixed(pf, platform, which);
        var ads = (o?.Ads ?? s.Ads) * Platforms.AdsFactor[platform];
        var voucher = o?.Voucher ?? s.Voucher;
        var ops = s.Pack + s.Ship;
        var profit = p - s.Cost - platformFee - ads - voucher - ops;
        return new UnitBreakdown(p, s.Cost, platformFee, ads, voucher, ops, profit);
    }

    public static double UnitProfit(Portfolio pf, Sku s, string platform, string which = Cur, double? price = null, CostOverride? o = null) =>
        Breakdown(pf, s, platform, which, price, o).Profit;

    /// <summary>Giá để giữ LN tuyệt đối theo biểu phí mới: P = (chi phí cố định + phí/đơn + LN mục tiêu) / (1 − %phí).</summary>
    public static double PriceKeepProfit(Portfolio pf, Sku s, string platform, double targetProfit)
    {
        var r = FeePct(pf, platform, s.Industry, Next);
        return (FlatCost(s, platform) + FeeFixed(pf, platform, Next) + targetProfit) / (1 - r);
    }

    /// <summary>Giá để giữ biên LN % theo biểu phí mới: P = (chi phí cố định + phí/đơn) / (1 − %phí − biên). Null nếu không thể.</summary>
    public static double? PriceKeepMargin(Portfolio pf, Sku s, string platform, double margin)
    {
        var d = 1 - FeePct(pf, platform, s.Industry, Next) - margin;
        return d > 0 ? (FlatCost(s, platform) + FeeFixed(pf, platform, Next)) / d : null;
    }

    /// <summary>Làm tròn lên bội số 1.000đ (giá niêm yết thực tế).</summary>
    public static double RoundUpThousand(double v) => Math.Ceiling(v / 1000) * 1000;
    public static double RoundThousand(double v) => Math.Round(v / 1000, MidpointRounding.AwayFromZero) * 1000;
}
