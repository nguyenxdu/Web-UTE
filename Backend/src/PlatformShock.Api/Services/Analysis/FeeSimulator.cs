using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Đầu vào máy tính lợi nhuận mỗi đơn (tỷ lệ dạng 0–1).</summary>
public sealed record FeeSimInput(
    string Platform = Platforms.Shopee, bool Mall = false, bool Household = true, string Category = "Các hạng mục khác",
    double Price = 200_000, int Items = 1, double SellerVoucher = 0, double BuyerShipping = 0,
    double Cost = 100_000, double Packaging = 3_000, double Roas = 8, double AffiliatePct = 0,
    double ReturnRate = 0.03, double ReturnCost = 35_000, double OtherCost = 0, double TargetMargin = 0.15,
    double FixedPct = 0.16, double TransPct = 0.06, double PerOrderFee = 3_000, double TaxPct = 0.015, bool VoucherXtra = false);

public sealed record FeeSimResult(
    double Revenue, double FixedFee, double TransFee, double PerOrderFee, double Tax, double VoucherXtra, double Wallet,
    double Goods, double Packaging, double Ads, double Affiliate, double ReturnReserve, double Other, double Profit, double Margin,
    double PlatformFees, double PlatformFeePct, double? RoasBreakeven, double MaxAdsSpend, double? BreakevenPrice, double? TargetPrice,
    IReadOnlyList<StructurePart> Structure);

public sealed record StructurePart(string Key, string Label, double Share);

/// <summary>
/// Mô phỏng lợi nhuận trên MỘT đơn hàng (tương tự máy tính phí Shopee/TikTok/Lazada):
///   Doanh thu hàng hóa = giá × số mặt hàng − phiếu giảm giá của shop
///   Phí sàn = phí cố định % + phí giao dịch % (tính cả phí ship người mua trả) + phí mỗi đơn + thuế khấu trừ + Voucher Xtra
///   Thanh toán vào ví = doanh thu − phí sàn
///   LN = ví − giá vốn − đóng gói − quảng cáo (DT ÷ ROAS) − hoa hồng liên kết − dự phòng hoàn (tỷ lệ hoàn × chi phí đơn hoàn) − chi phí khác
/// Giá hòa vốn / giá theo lãi mục tiêu giải phương trình tuyến tính theo doanh thu, làm tròn lên 100đ.
/// </summary>
public static class FeeSimulator
{
    public const double VoucherCap = 50_000;
    public static double VoucherRate(string platform) => platform == Platforms.Shopee ? 0.055 : 0.05;

    /// <summary>Phí mặc định theo sàn: phí giao dịch & phí mỗi đơn; thuế 1,5% nếu hộ kinh doanh/cá nhân.</summary>
    public static (double Trans, double PerOrder, double Tax) MarketDefaults(string platform, bool household) =>
        (platform switch { Platforms.Shopee => 0.06, Platforms.TikTok => 0.05, _ => 0.04 }, 3_000, household ? 0.015 : 0);

    /// <summary>Phí cố định mặc định theo danh mục: mức cao nhất của khoảng, riêng điện thoại & laptop dùng mức thấp nhất.</summary>
    public static double DefaultFixedPct(string category, double min, double max) =>
        category is "Điện thoại và máy tính bảng" or "Máy tính xách tay và máy tính để bàn" ? min : max;

    public static FeeSimResult Run(FeeSimInput i)
    {
        var items = Math.Max(1, i.Items);
        var revenue = Math.Max(0, i.Price * items - i.SellerVoucher);
        var fixedFee = revenue * i.FixedPct;
        var trans = (revenue + i.BuyerShipping) * i.TransPct;
        var tax = revenue * i.TaxPct;
        var vr = VoucherRate(i.Platform);
        var voucher = i.VoucherXtra ? Math.Min(revenue * vr, VoucherCap * items) : 0;
        var platformFees = fixedFee + trans + i.PerOrderFee + tax + voucher;
        var wallet = revenue - platformFees;
        var goods = i.Cost * items;
        var ads = i.Roas > 0 ? revenue / i.Roas : 0;
        var aff = revenue * i.AffiliatePct;
        var reserve = i.ReturnRate * i.ReturnCost;
        var profit = wallet - goods - i.Packaging - ads - aff - reserve - i.OtherCost;
        var maxAds = profit + ads;

        // LN(R) = R·k − C (bỏ qua trần Voucher Xtra)
        var k = 1 - i.FixedPct - i.TransPct - i.TaxPct - (i.VoucherXtra ? vr : 0) - i.AffiliatePct - (i.Roas > 0 ? 1 / i.Roas : 0);
        var c = i.BuyerShipping * i.TransPct + i.PerOrderFee + goods + i.Packaging + reserve + i.OtherCost;
        double? PriceFor(double margin) => k - margin > 0 ? Math.Ceiling(((c / (k - margin)) + i.SellerVoucher) / items / 100) * 100 : null;

        var structure = revenue <= 0 ? new List<StructurePart>() : new List<StructurePart>
        {
            new("goods", "Hàng hóa", goods / revenue),
            new("fees", "Phí giao dịch và thuế", platformFees / revenue),
            new("marketing", "Quảng cáo và tiếp thị liên kết", (ads + aff) / revenue),
            new("other", "Đóng gói, trả hàng, các khoản phí khác", (i.Packaging + reserve + i.OtherCost) / revenue),
            new("profit", "Lợi nhuận", Math.Max(0, profit) / revenue),
        };
        return new FeeSimResult(revenue, fixedFee, trans, i.PerOrderFee, tax, voucher, wallet, goods, i.Packaging, ads, aff, reserve, i.OtherCost,
            profit, revenue == 0 ? 0 : profit / revenue, platformFees, revenue == 0 ? 0 : platformFees / revenue,
            maxAds > 0 ? revenue / maxAds : null, Math.Max(0, maxAds), PriceFor(0), PriceFor(i.TargetMargin), structure);
    }
}
