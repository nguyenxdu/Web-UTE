using PlatformShock.Api.Domain;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Api.Services.Analysis;

/// <summary>Giả định What-if (đơn vị %; Fee là điểm % phí sàn tăng thêm).</summary>
public sealed record WhatIf(double Price = 0, double Voucher = 0, double Ads = 0, double Fee = 0);

/// <summary>Kết quả một kịch bản (sản lượng/doanh thu/LN theo tháng).</summary>
public sealed record Scenario(
    int Key, string Name, string Description, double Price, double Qty, double Revenue, double Fee,
    double Unit, double Profit, bool Capped, double VsBase, IReadOnlyList<string> NextSteps);

public sealed record SimulationResult(string Sku, string Platform, double Elasticity, double Base, List<Scenario> Scenarios, int BestKey);

/// <summary>
/// Bước 11 – AI mô phỏng chiến lược kinh doanh cho 1 SKU trên 1 sàn.
/// KB1 giữ giá · KB2 tăng giá bù phí · KB3 tối ưu KM/QC · KB4 Flash Sale trước hiệu lực · KB5 What-if.
/// ponytail: mô hình cầu tuyến tính theo độ co giãn giá; thay bằng mô hình ML dự báo khi có dữ liệu thật.
/// </summary>
public static class Simulator
{
    public const double DefaultElasticity = -1.3;

    /// <summary>Các bước tiếp theo sau khi người bán chọn một kịch bản.</summary>
    public static readonly IReadOnlyDictionary<int, string[]> NextSteps = new Dictionary<int, string[]>
    {
        [1] = ["Theo dõi biên LN hàng tuần, đặt cảnh báo nếu biên < 5%.", "Cân nhắc chuyển một phần tồn kho sang sàn có phí thấp hơn.", "Rà soát lại chi phí đóng gói/vận chuyển để bù phần phí tăng."],
        [2] = ["Cập nhật giá trên sàn trước ngày hiệu lực, thông báo khách hàng thân thiết.", "Theo dõi tỷ lệ chuyển đổi 7 ngày sau khi tăng giá.", "Nếu sản lượng giảm hơn dự báo, chuyển sang kịch bản kết hợp voucher."],
        [3] = ["Giảm voucher đại trà, giữ voucher cho khách quay lại.", "Tập trung ngân sách QC vào khung giờ có ROAS cao.", "Theo dõi thứ hạng tìm kiếm của sản phẩm sau khi cắt QC."],
        [4] = ["Đăng ký Flash Sale trước ngày phí mới có hiệu lực.", "Chuẩn bị tồn kho và năng lực xử lý đơn cho sản lượng tăng.", "Sau hiệu lực, quay lại giá chuẩn và đánh giá lại kịch bản 2/3."],
        [5] = ["Lưu kịch bản tùy chỉnh để so sánh với thực tế.", "Kiểm tra giả định độ co giãn với dữ liệu tháng gần nhất.", "Đưa vào đề xuất nếu lợi nhuận cao hơn phương án AI."],
    };

    public static SimulationResult Run(Portfolio pf, Sku s, string p, double e = DefaultElasticity, WhatIf? wi = null)
    {
        wi ??= new WhatIf();
        double q0 = s.SoldOn(p), p0 = s.Price, cur = UnitProfit(pf, s, p, Cur);
        var baseProfit = cur * q0;

        Scenario Mk(int key, string name, string desc, double price, double qty, string which, CostOverride? o = null)
        {
            var b = Breakdown(pf, s, p, which, price, o);
            var q = Math.Min(qty, s.Stock);
            return new Scenario(key, name, desc, price, q, price * q, b.Platform * q, b.Profit, b.Profit * q, qty > s.Stock, b.Profit * q - baseProfit, NextSteps[key]);
        }

        var p2 = RoundThousand(PriceKeepProfit(pf, s, p, cur));
        var fsPrice = RoundThousand(p0 * 0.88);

        var list = new List<Scenario>
        {
            Mk(1, "Giữ nguyên giá", "Chấp nhận lợi nhuận/đơn giảm theo phí mới.", p0, q0, Next),
            Mk(2, "Tăng giá bù phí", $"Tăng lên {Fmt.Vnd(p2)} để giữ {Fmt.Vnd(cur)}/đơn; sản lượng giảm theo độ co giãn.", p2, q0 * (1 + e * (p2 - p0) / p0), Next),
            Mk(3, "Giữ giá, tối ưu KM/QC", "Giảm 50% voucher, 30% quảng cáo; sản lượng giảm ~8%.", p0, q0 * 0.92, Next, new CostOverride(Ads: s.Ads * 0.7, Voucher: s.Voucher * 0.5)),
        };

        // KB4: nửa tháng Flash Sale (−12%, phí chương trình +2%, sản lượng ×1.55) trước hiệu lực,
        //      nửa tháng sau hiệu lực về giá chuẩn (sản lượng ×0.9).
        var pre = Breakdown(pf, s, p, Cur, fsPrice, new CostOverride(ExtraPct: 0.02));
        var post = Breakdown(pf, s, p, Next);
        double qPre = q0 * 0.5 * 1.55, qPost = q0 * 0.5 * 0.9, q4 = qPre + qPost;
        var profit4 = pre.Profit * qPre + post.Profit * qPost;
        list.Add(new Scenario(4, "Flash Sale trước hiệu lực",
            $"Giảm còn {Fmt.Vnd(fsPrice)} (−12%) nửa tháng trước ngày áp dụng phí mới, phí chương trình +2%.",
            fsPrice, Math.Min(q4, s.Stock), fsPrice * qPre + p0 * qPost, pre.Platform * qPre + post.Platform * qPost,
            q4 == 0 ? 0 : profit4 / q4, profit4, q4 > s.Stock, profit4 - baseProfit, NextSteps[4]));

        // KB5: What-if do người bán tự chỉnh (giá, voucher, QC, phụ thu phí)
        var pw = p0 * (1 + wi.Price / 100);
        var qw = q0 * (1 + e * wi.Price / 100) * (1 + 0.2 * wi.Ads / 100) * (1 + 0.15 * wi.Voucher / 100);
        list.Add(Mk(5, "What-if tùy chỉnh", "Kịch bản theo giả định bạn nhập.", pw, Math.Max(0, qw), Next,
            new CostOverride(Ads: s.Ads * (1 + wi.Ads / 100), Voucher: s.Voucher * (1 + wi.Voucher / 100), ExtraPct: wi.Fee / 100)));

        // AI chọn phương án có LN kỳ vọng cao nhất trong 4 kịch bản chuẩn (không mặc định giảm giá).
        var best = list.Take(4).Aggregate((a, b) => b.Profit > a.Profit ? b : a);
        return new SimulationResult(s.Code, p, e, baseProfit, list, best.Key);
    }
}
