using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using static PlatformShock.Api.Services.Analysis.FeeEngine;

namespace PlatformShock.Tests;

/// <summary>
/// Kiểm thử công thức tài chính xác định – đối chiếu với ví dụ trong tài liệu VÒNG 1
/// và với kết quả frontend (app.js) trên cùng dữ liệu mẫu.
/// </summary>
public class AnalysisTests
{
    /// <summary>Portfolio với biểu phí mẫu giống data.js.</summary>
    internal static Portfolio SamplePortfolio(params Sku[] skus)
    {
        FeeSet F(double nga, double ngb, double pay, double svc, double fix) =>
            new() { Commission = new() { ["NGA"] = nga, ["NGB"] = ngb, ["*"] = nga }, Payment = pay, Service = svc, Fixed = fix };
        var pols = new Dictionary<string, PlatformPolicy>
        {
            ["SHO"] = new() { Platform = "SHO", Current = F(0.10, 0.10, 0.05, 0.03, 0), Next = F(0.12, 0.13, 0.05, 0.03, 3000), Effective = new DateOnly(2026, 12, 1) },
            ["TTK"] = new() { Platform = "TTK", Current = F(0.08, 0.09, 0.04, 0.03, 0), Next = F(0.08, 0.09, 0.05, 0.03, 0), Effective = new DateOnly(2026, 12, 15) },
            ["LAZ"] = new() { Platform = "LAZ", Current = F(0.09, 0.10, 0.04, 0.03, 3000) },
        };
        var docs = new List<PolicyDoc>
        {
            new() { Code = "P-SHO-2611", Platform = "SHO", Title = "Phí cố định", Status = PolicyStatus.Upcoming, Change = "10% → 13%", Effective = new DateOnly(2026, 12, 1) },
            new() { Code = "P-TTK-2604", Platform = "TTK", Title = "Cũ", Status = PolicyStatus.Expired, Change = "3% → 4%" },
        };
        return new Portfolio(skus.Length > 0 ? skus : [Srm()], pols, docs, new Dictionary<string, string> { ["NGA"] = "Thời trang", ["NGB"] = "Mỹ phẩm" });
    }

    /// <summary>SKU NGB-SRM-01 trong data.js.</summary>
    internal static Sku Srm() => new()
    {
        Code = "NGB-SRM-01", Name = "Sữa rửa mặt dịu nhẹ 150ml", Industry = "NGB", Price = 200000, Cost = 100000, Pack = 5000, Ship = 8000,
        Ads = 12000, Voucher = 6000, Stock = 1200, Sold = new() { ["SHO"] = 420, ["TTK"] = 380, ["LAZ"] = 160 },
    };

    [Fact]
    public void DocExample_FeeRise10To15_ProfitAndKeepPrice()
    {
        // Tài liệu mục 4.4: giá 100.000, vốn 60.000, phí sàn 10% → 15%
        var s = new Sku { Code = "A", Name = "Sản phẩm A", Industry = "X", Price = 100000, Cost = 60000, Sold = new() { ["SHO"] = 1 } };
        var pol = new PlatformPolicy
        {
            Platform = "SHO",
            Current = new FeeSet { Commission = new() { ["*"] = 0.10 } },
            Next = new FeeSet { Commission = new() { ["*"] = 0.15 } },
        };
        var pf = new Portfolio([s], new Dictionary<string, PlatformPolicy> { ["SHO"] = pol, ["TTK"] = pol, ["LAZ"] = pol }, [], new Dictionary<string, string>());

        Assert.Equal(30000, UnitProfit(pf, s, "SHO", Cur), 6);
        Assert.Equal(25000, UnitProfit(pf, s, "SHO", Next), 6);
        Assert.Equal(0.30, Breakdown(pf, s, "SHO", Cur).Margin, 6);
        // Giá giữ LN 30.000đ: (60.000 + 30.000) / (1 − 15%) ≈ 105.882,35 → tài liệu ghi "khoảng 105.883"
        Assert.Equal(105882.35, PriceKeepProfit(pf, s, "SHO", 30000), 2);
        Assert.Equal(106000, RoundUpThousand(PriceKeepProfit(pf, s, "SHO", 30000))); // giá niêm yết làm tròn lên
    }

    [Fact]
    public void Breakdown_MatchesFrontendForSampleSku()
    {
        var pf = SamplePortfolio();
        var s = pf.Skus[0];
        // SHO hiện tại: 18% × 200k = 36k; QC 12k; voucher 6k; vận hành 13k → LN 33k
        var cur = Breakdown(pf, s, "SHO", Cur);
        Assert.Equal(36000, cur.Platform, 6);
        Assert.Equal(33000, cur.Profit, 6);
        // SHO mới: 21% × 200k + 3k = 45k → LN 24k
        Assert.Equal(24000, UnitProfit(pf, s, "SHO", Next), 6);
        // TikTok: QC × 1.6 = 19.2k; phí 16% → 32k; LN = 200k−100k−32k−19.2k−6k−13k = 29.8k
        Assert.Equal(29800, UnitProfit(pf, s, "TTK", Cur), 6);
        // Lazada không đổi → next = cur
        Assert.Equal(UnitProfit(pf, s, "LAZ", Cur), UnitProfit(pf, s, "LAZ", Next), 6);
    }

    [Fact]
    public void KeepMarginPrice_RestoresMargin()
    {
        var pf = SamplePortfolio();
        var s = pf.Skus[0];
        var m = Breakdown(pf, s, "SHO", Cur).Margin;
        var p = PriceKeepMargin(pf, s, "SHO", m)!.Value;
        Assert.Equal(m, Breakdown(pf, s, "SHO", Next, p).Margin, 9);
        Assert.Null(PriceKeepMargin(pf, s, "SHO", 0.95)); // biên không thể đạt
    }

    [Fact]
    public void ImpactRows_LevelsAndMonthly()
    {
        var pf = SamplePortfolio();
        var rows = ImpactAnalyzer.Rows(pf);
        Assert.Equal(3, rows.Count);
        var sho = rows.Single(r => r.Platform == "SHO");
        Assert.Equal(-9000, sho.Delta, 6);
        Assert.Equal(-9000 * 420, sho.Monthly, 6);
        Assert.Equal("warn", sho.Level);           // giảm 27% → trung bình
        Assert.Equal("grey", rows.Single(r => r.Platform == "LAZ").Level);
        Assert.True(sho.KeepMarginPrice > pf.Skus[0].Price);
    }

    [Theory]
    [InlineData(10000, 9500, "Thấp")]       // giảm 5%
    [InlineData(10000, 8000, "Trung bình")] // giảm 20%
    [InlineData(10000, 7000, "Cao")]        // giảm 30% (chạm ngưỡng)
    [InlineData(10000, -1, "Thua lỗ")]      // chuyển sang lỗ
    [InlineData(10000, 10000, "Không đổi")]
    public void Level_Thresholds(double cur, double next, string expected)
    {
        var a = new UnitBreakdown(100000, 0, 0, 0, 0, 0, cur);
        var b = new UnitBreakdown(100000, 0, 0, 0, 0, 0, next);
        Assert.Equal(expected, ImpactAnalyzer.Level(a, b, next - cur).Label);
    }

    [Fact]
    public void Totals_SumAcrossPlatforms()
    {
        var pf = SamplePortfolio();
        var t = ImpactAnalyzer.Totals(pf, Cur);
        Assert.Equal(200000 * (420 + 380 + 160), t.Revenue, 3);
        Assert.Equal(t.ByPlatform.Values.Sum(x => x.Profit), t.Profit, 3);
    }

    [Fact]
    public void Simulator_ProducesFiveScenarios_BestIsMaxOfFirstFour()
    {
        var pf = SamplePortfolio();
        var r = Simulator.Run(pf, pf.Skus[0], "SHO");
        Assert.Equal(5, r.Scenarios.Count);
        Assert.Equal(33000 * 420, r.Base, 3);
        Assert.Equal(24000 * 420, r.Scenarios[0].Profit, 3);              // KB1 giữ giá
        Assert.Equal(r.Scenarios.Take(4).Max(x => x.Profit), r.Scenarios.First(x => x.Key == r.BestKey).Profit);
        // KB2: giá mới giữ được LN/đơn cũ (sai số do làm tròn 1.000đ)
        Assert.InRange(r.Scenarios[1].Unit, 33000 - 1000, 33000 + 1000);
        // What-if mặc định = giữ nguyên giá
        Assert.Equal(r.Scenarios[0].Profit, r.Scenarios[4].Profit, 3);
    }

    [Fact]
    public void Simulator_CapsQuantityByStock()
    {
        var s = Srm();
        s.Stock = 100;
        var pf = SamplePortfolio(s);
        var r = Simulator.Run(pf, s, "SHO");
        Assert.All(r.Scenarios, x => Assert.True(x.Qty <= 100));
        Assert.True(r.Scenarios[0].Capped);
    }

    [Fact]
    public void Allocator_SharesSumToOne()
    {
        var pf = SamplePortfolio();
        var rank = Allocator.Ranking(pf);
        Assert.Equal(1, rank.Sum(x => x.Share), 9);
        Assert.Equal(3, rank.Count);
    }

    [Fact]
    public void PolicyComparer_CheapestUsesTotalFee()
    {
        var pf = SamplePortfolio();
        var groups = PolicyGroups.All;
        // Kết quả là object ẩn danh → đọc qua JSON
        var res = System.Text.Json.JsonSerializer.SerializeToElement(PolicyComparer.Compare(pf, Platforms.All, groups, "NGB", 200000));
        var costs = res.GetProperty("costs").EnumerateArray().ToList();
        // Sau thay đổi: SHO 45k, TTK 34k, LAZ 37k → TikTok thấp nhất
        Assert.Equal("TTK", res.GetProperty("cheapest").GetString());
        Assert.Equal(45000, costs.Single(c => c.GetProperty("Platform").GetString() == "SHO").GetProperty("Next").GetDouble(), 6);
        Assert.Equal("phí cố định/hoa hồng 10% → 13%, phí cố định 0đ → 3.000đ/đơn", PolicyComparer.DescribeChange(pf, "SHO", "NGB"));
    }

    [Fact]
    public void Alerts_IncludeUpcomingPoliciesOnly()
    {
        var alerts = AlertBuilder.Build(SamplePortfolio());
        Assert.Contains(alerts, a => a.Id == "P-SHO-2611" && a.Type == "policy");
        Assert.DoesNotContain(alerts, a => a.Id == "P-TTK-2604");
    }

    [Fact]
    public void Recommendations_GainNonNegative()
    {
        var recs = RecommendationBuilder.Build(SamplePortfolio());
        Assert.NotEmpty(recs);
        Assert.All(recs, r => Assert.True(r.Gain >= 0));   // phương án tốt nhất luôn ≥ giữ nguyên
    }

    // Dashboard – tiêu chí phân loại trạng thái SKU (FixEssueWeb: Nguy cơ thua lỗ ưu tiên hơn mức %)
    [Theory]
    [InlineData(100, 85, SkuStatus.Strong)]   // −15% → Giảm mạnh
    [InlineData(100, 90, SkuStatus.Strong)]   // −10% đúng ngưỡng → Giảm mạnh
    [InlineData(100, 92, SkuStatus.Watch)]    // −8%  → Cần theo dõi
    [InlineData(100, 95, SkuStatus.Watch)]    // −5%  → Cần theo dõi
    [InlineData(100, 97, SkuStatus.Note)]     // −3%  → Lưu ý
    [InlineData(100, 110, SkuStatus.Better)]  // tăng → Cải thiện
    [InlineData(100, 0, SkuStatus.Loss)]      // LN = 0 → Nguy cơ thua lỗ
    [InlineData(100, -5, SkuStatus.Loss)]
    [InlineData(-20, 30, SkuStatus.Better)]
    [InlineData(100, 100, SkuStatus.Same)]
    public void SkuStatus_FollowsThresholds(double before, double after, string expected) =>
        Assert.Equal(expected, SkuStatus.Classify(before, after).Status);

    [Fact]
    public void SkuStatus_ChangeRateFormula() =>
        Assert.Equal(-0.112, SkuStatus.ChangeRate(58.56, 52.0), 3); // [(LN sau − LN trước) / LN trước]

    // ---- Tính giá (PricingEngine) ----
    static FeeSet PFee(double comm, double pay, double fix) => new() { Commission = new() { ["*"] = comm }, Payment = pay, Fixed = fix };

    [Fact]
    public void Pricing_ShopeeFeeLines_MatchSpec()
    {
        // Giá 200.000, phí giao dịch 6%, phí cố định 12%, hạ tầng 3.000, Voucher Xtra 5,5% (11.000 < 50.000), PiShip 2.700, GTGT 1%, TNCN 0,5%
        var f = PricingEngine.Fees("SHO", 200_000, PFee(0.12, 0.06, 3000), "NGA", false, 0, new PricingOptions(0.02, true));
        Assert.Equal(12_000, f.Lines["trans"], 6);
        Assert.Equal(24_000, f.Lines["commission"], 6);
        Assert.Equal(3_000, f.Lines["infra"], 6);
        Assert.Equal(4_000, f.Lines["affiliate"], 6);
        Assert.Equal(11_000, f.Lines["voucher"], 6);
        Assert.Equal(2_700, f.Lines["piship"], 6);
        Assert.Equal(2_000, f.Lines["vat"], 6);
        Assert.Equal(1_000, f.Lines["pit"], 6);
        Assert.Equal(59_700, f.Total, 6);
    }

    [Fact]
    public void Pricing_VoucherCappedAt50k_AndTikTokOrderFee_AndLazadaColumns()
    {
        var tt = PricingEngine.Fees("TTK", 2_000_000, PFee(0.08, 0.05, 0), "NGA", false, 0, new PricingOptions(0, true));
        Assert.Equal(50_000, tt.Lines["voucher"], 6);          // MIN(2.000.000 × 5%; 50.000)
        Assert.Equal(3_000, tt.Lines["order"], 6);              // phí xử lý đơn mặc định
        var lz = PricingEngine.Fees("LAZ", 100_000, PFee(0.04, 0.06, 3000), "NGA", false, 0, new PricingOptions(0.1, true));
        Assert.Equal(["trans", "commission", "infra"], lz.Lines.Keys.ToArray()); // Lazada không có affiliate/voucher/thuế
        Assert.Equal(13_000, lz.Total, 6);
        // Shop Mall: cộng chênh lệch Mall – thường của danh mục
        var mall = PricingEngine.Fees("SHO", 100_000, PFee(0.10, 0.06, 0), "NGA", true, 0.03, new PricingOptions());
        Assert.Equal(13_000, mall.Lines["commission"], 6);
    }

    [Fact]
    public void Pricing_ProfitAfter_IsCurrentMinusExtraFees()
    {
        var s = Srm(); // giá 200.000, vốn 100.000, đóng gói 5.000, ship 8.000, QC 12.000, voucher 6.000
        var pol = new PlatformPolicy { Platform = "SHO", Current = PFee(0.10, 0.06, 0), Next = PFee(0.13, 0.06, 3000) };
        var r = PricingEngine.Compute("SHO", s, 200_000, pol, "next", false, 0, new PricingOptions());
        // Phí hiện tại = 12.000 + 20.000 + 0 + 2.700 + 2.000 + 1.000 = 37.700 → LN hiện tại = 200.000 − 131.000 − 37.700
        Assert.Equal(31_300, r.ProfitBefore, 6);
        // Phí mới tăng 6.000 (hoa hồng) + 3.000 (hạ tầng) → LN sau = 31.300 − 9.000
        Assert.Equal(22_300, r.ProfitAfter, 6);
    }

    [Fact]
    public void Pricing_SuggestedPrice_Formula()
    {
        // Ví dụ tài liệu: LN sau thay đổi 40.000, mong muốn +3% → LN mục tiêu 41.200
        var fees = new PricingFees([], 0, 0.20, 3000);
        var (target, price) = PricingEngine.Suggest(40_000, 0.03, 100_000, fees);
        Assert.Equal(41_200, target, 6);
        Assert.Equal((41_200 + 100_000 + 3000) / 0.8, price!.Value, 6);
        // Tỷ lệ mong muốn 0% → giá đề xuất đúng bằng giá hiện tại (công thức nhất quán)
        var s = Srm();
        var pol = new PlatformPolicy { Platform = "TTK", Current = PFee(0.09, 0.04, 0), Next = PFee(0.09, 0.05, 0) };
        var r = PricingEngine.Compute("TTK", s, 200_000, pol, "next", false, 0, new PricingOptions(0.05, true));
        Assert.Equal(200_000, PricingEngine.Suggest(r.ProfitAfter, 0, PricingEngine.OwnCost(s, "TTK"), r.New).Price!.Value, 3);
    }

    // ---- Mô phỏng lợi nhuận mỗi đơn: đối chiếu ví dụ trong FixEssueWeb.pdf (Shopee, cửa hàng tiêu chuẩn, hộ cá nhân, Sách & VPP) ----
    [Fact]
    public void FeeSim_MatchesSpecExample()
    {
        var r = FeeSimulator.Run(new FeeSimInput(Platform: "SHO", Category: "Sách và văn phòng phẩm", Price: 200_000, Items: 1, SellerVoucher: 10_000,
            BuyerShipping: 0, Cost: 100_000, Packaging: 3_000, Roas: 8, AffiliatePct: 0, ReturnRate: 0.03, ReturnCost: 35_000, OtherCost: 0,
            TargetMargin: 0.15, FixedPct: 0.16, TransPct: 0.06, PerOrderFee: 3_000, TaxPct: 0.015));
        Assert.Equal(190_000, r.Revenue, 6);       // Doanh thu hàng hóa
        Assert.Equal(30_400, r.FixedFee, 6);       // Phí cố định 16%
        Assert.Equal(11_400, r.TransFee, 6);       // Phí giao dịch 6%
        Assert.Equal(2_850, r.Tax, 6);             // Thuế khấu trừ 1,5%
        Assert.Equal(142_350, r.Wallet, 6);        // Thanh toán vào ví
        Assert.Equal(23_750, r.Ads, 6);            // Quảng cáo ROAS 8
        Assert.Equal(1_050, r.ReturnReserve, 6);   // Trả lại dự trữ
        Assert.Equal(14_550, r.Profit, 6);         // LN mỗi đơn
        Assert.Equal(0.077, r.Margin, 3);          // 7,7%
        Assert.Equal(0.251, r.PlatformFeePct, 3);  // Phí & thuế 25,1%
        Assert.Equal(38_300, r.MaxAdsSpend, 6);    // Chi QC tối đa để hòa vốn
        Assert.Equal(4.96, r.RoasBreakeven!.Value, 2);
        Assert.Equal(177_300, r.BreakevenPrice);   // Giá hòa vốn
        Assert.Equal(228_500, r.TargetPrice);      // Giá bán với lợi nhuận 15%
        Assert.Equal(1, r.Structure.Sum(x => x.Share), 6);
    }

    [Fact]
    public void FeeSim_DefaultsAndVoucherCap()
    {
        Assert.Equal(0.16, FeeSimulator.DefaultFixedPct("Sách và văn phòng phẩm", 0.11, 0.16));     // mức cao nhất
        Assert.Equal(0.02, FeeSimulator.DefaultFixedPct("Điện thoại và máy tính bảng", 0.02, 0.15)); // điện thoại: mức thấp nhất
        Assert.Equal(0, FeeSimulator.MarketDefaults("SHO", household: false).Tax);                   // công ty: không khấu trừ
        var r = FeeSimulator.Run(new FeeSimInput(Price: 2_000_000, VoucherXtra: true, Roas: 0));
        Assert.Equal(50_000, r.VoucherXtra, 6);
    }

    [Theory]
    [InlineData("SKU nào sẽ bị lỗ?", "lỗ")]
    [InlineData("Nên ưu tiên bán sàn nào?", "thứ tự ưu tiên")]
    [InlineData("Shopee thay đổi phí gì?", "Shopee thay đổi từ 01/12/2026")]
    [InlineData("Tổng lợi nhuận thay đổi ra sao?", "Lợi nhuận tháng hiện tại")]
    [InlineData("Sữa rửa mặt nên làm gì?", "NGB-SRM-01")]
    [InlineData("xin chào", "Mình có thể trả lời")]
    public void Assistant_RoutesQuestions(string q, string expected) =>
        Assert.Contains(expected, Assistant.Answer(SamplePortfolio(), q));
}
