using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Domain;
using static PlatformShock.Api.Domain.Platforms;

namespace PlatformShock.Api.Data;

/// <summary>
/// Dữ liệu MÔ PHỎNG cho MVP (có gắn nhãn), giống hệt frontend/data.js.
/// Mọi con số chỉ mang tính minh họa.
/// </summary>
public static class SeedData
{
    public const string SampleFileName = "du-lieu-mau.csv";
    public const string DemoEmail = "demo@platformshock.ai";
    public const string DemoPassword = "demo123";

    static DateOnly D(int d, int m, int y) => new(y, m, d);

    /// <summary>Trang thông báo chính sách chính thức cho người bán của từng sàn.</summary>
    public static string OfficialSource(string platform) => platform switch
    {
        Shopee => "https://banhang.shopee.vn/edu/",
        TikTok => "https://seller-vn.tiktok.com/university/",
        _ => "https://sellercenter.lazada.vn/",
    };

    static FeeSet Fee(double nga, double ngb, double payment, double service, double fixedFee, double other = 0.10) => new()
    {
        Commission = new() { ["NGA"] = nga, ["NGB"] = ngb, ["*"] = other },
        Payment = payment,
        Service = service,
        Fixed = fixedFee,
    };

    /// <summary>
    /// Dữ liệu mặc định cho doanh nghiệp mới: ngành hàng, biểu phí 3 sàn và thư viện chính sách.
    /// (Chính sách là dữ liệu công khai được "import" sẵn – Bước 6.)
    /// </summary>
    public static void AddCompanyDefaults(AppDbContext db, Company c)
    {
        c.Industries.Add(new Industry { Code = "NGA", Name = "Thời trang", Category = "Thời trang, giày dép, túi xách" });
        c.Industries.Add(new Industry { Code = "NGB", Name = "Mỹ phẩm", Category = "Vẻ đẹp" });

        db.PlatformPolicies.AddRange(
            new PlatformPolicy
            {
                CompanyId = c.Id, Platform = Shopee,
                Current = Fee(0.10, 0.10, 0.06, 0.02, 0),   // phí xử lý giao dịch Shopee 6%
                Next = Fee(0.12, 0.13, 0.06, 0.02, 3000, 0.12),
                Effective = D(1, 12, 2026), Announced = D(5, 11, 2026),
                Shipping = "Hỗ trợ phí ship qua gói Freeship Xtra (6%, tối đa 50.000đ/sp)",
                Returns = "Trả hàng 15 ngày, người bán chịu phí ship hoàn nếu lỗi sản phẩm",
                Promo = "Flash Sale: giảm tối thiểu 10%, đánh giá shop ≥ 4.5",
                AdsInfo = "Shopee Ads CPC, gói hỗ trợ người bán mới 3 tháng",
            },
            new PlatformPolicy
            {
                CompanyId = c.Id, Platform = TikTok,
                Current = Fee(0.08, 0.09, 0.04, 0.03, 0, 0.08),
                Next = Fee(0.08, 0.09, 0.05, 0.03, 0, 0.08),
                Effective = D(15, 12, 2026), Announced = D(10, 11, 2026),
                Shipping = "Phí vận chuyển theo đối tác, chương trình Freeship 5%",
                Returns = "Trả hàng 7 ngày, phí hoàn theo nguyên nhân",
                Promo = "Flash Sale/Live: giảm tối thiểu 15%, phí chương trình 2%",
                AdsInfo = "GMV Max, ngân sách tối thiểu 200.000đ/ngày",
            },
            new PlatformPolicy
            {
                CompanyId = c.Id, Platform = Lazada,
                Current = Fee(0.09, 0.10, 0.04, 0.03, 3000, 0.09),
                Next = null,
                Shipping = "Freeship Max 5.5%, tối đa 40.000đ/sp",
                Returns = "Trả hàng 15 ngày (LazMall 30 ngày)",
                Promo = "Mega Sale: giảm tối thiểu 10%, cần tham gia LazFlash",
                AdsInfo = "Sponsored Discovery CPC",
            });

        PolicyDoc Doc(string code, string p, string title, string group, string ind, DateOnly eff, string st, string change,
            string? feeType = null, string? industry = null, double? oldV = null, double? newV = null) => new()
        {
            CompanyId = c.Id, Code = code, Platform = p, Title = title, Group = group, Industries = ind,
            Effective = eff, Status = st, Change = change, FeeType = feeType, Industry = industry, OldValue = oldV, NewValue = newV,
            SourceUrl = OfficialSource(p), Announced = eff.AddDays(-25),
        };
        db.PolicyDocs.AddRange(
            Doc("P-SHO-2611", Shopee, "Điều chỉnh phí cố định ngành Mỹ phẩm & Thời trang", PolicyGroups.Commission, "NGA, NGB", D(1, 12, 2026), PolicyStatus.Upcoming, "Mỹ phẩm 10% → 13%, Thời trang 10% → 12%", FeeTypes.Commission),
            Doc("P-SHO-2612", Shopee, "Áp dụng phí hạ tầng 3.000đ/đơn", PolicyGroups.Service, "Tất cả", D(1, 12, 2026), PolicyStatus.Upcoming, "0đ → 3.000đ/đơn", FeeTypes.Fixed, null, 0, 3000),
            Doc("P-TTK-2611", TikTok, "Điều chỉnh phí xử lý giao dịch", PolicyGroups.Payment, "Tất cả", D(15, 12, 2026), PolicyStatus.Upcoming, "4% → 5%", FeeTypes.Payment, null, 0.04, 0.05),
            Doc("P-SHO-2607", Shopee, "Phí cố định ngành Mỹ phẩm (bản cũ gần nhất)", PolicyGroups.Commission, "NGB", D(1, 7, 2026), PolicyStatus.Active, "8% → 10%", FeeTypes.Commission, "NGB", 0.08, 0.10),
            Doc("P-LAZ-2609", Lazada, "Chương trình Freeship Max", PolicyGroups.Shipping, "Tất cả", D(1, 9, 2026), PolicyStatus.Active, "5% → 5.5%"),
            Doc("P-TTK-2604", TikTok, "Phí xử lý giao dịch (đã thay thế)", PolicyGroups.Payment, "Tất cả", D(1, 4, 2026), PolicyStatus.Expired, "3% → 4%", FeeTypes.Payment, null, 0.03, 0.04));
    }

    /// <summary>Gian hàng mẫu cho tài khoản demo: 2 shop Shopee, 2 shop TikTok Shop, 1 shop Lazada.</summary>
    public static void AddDemoShops(Company c)
    {
        Shop S(string p, int seq, string name, string type, params string[] inds) =>
            new() { CompanyId = c.Id, Platform = p, Seq = seq, Name = name, Type = type, Industries = [.. inds] };
        c.Shops.AddRange([
            S(Shopee, 1, "ABC Fashion Shopee", ShopTypes.Normal, "NGA"),
            S(Shopee, 2, "ABC Beauty Mall", ShopTypes.Mall, "NGB"),
            S(TikTok, 1, "ABC Fashion TikTok", ShopTypes.Normal, "NGA"),
            S(TikTok, 2, "ABC Beauty TikTok", ShopTypes.Normal, "NGB"),
            S(Lazada, 1, "ABC Official LazMall", ShopTypes.Mall, "NGA", "NGB"),
        ]);
    }

    /// <summary>10 SKU mẫu + lịch sử 6 tháng + số liệu theo dõi hiệu quả. SKU được phân bổ vào các shop đã khai báo.</summary>
    public static async Task LoadSampleDataAsync(AppDbContext db, int companyId)
    {
        await db.ShopSkus.Where(x => x.CompanyId == companyId).ExecuteDeleteAsync();
        await db.Skus.Where(x => x.CompanyId == companyId).ExecuteDeleteAsync();
        await db.MonthlyStats.Where(x => x.CompanyId == companyId).ExecuteDeleteAsync();
        await db.TrackingPoints.Where(x => x.CompanyId == companyId).ExecuteDeleteAsync();

        Sku S(string code, string name, string ind, double price, double cost, double pack, double ship, double ads, double voucher, int stock, int sho, int ttk, int laz, double ret) => new()
        {
            CompanyId = companyId, Code = code, Name = name, Industry = ind, Price = price, Cost = cost, Pack = pack, Ship = ship,
            Ads = ads, Voucher = voucher, Stock = stock, ReturnRate = ret, CancelRate = 0.01,
            Sold = new() { [Shopee] = sho, [TikTok] = ttk, [Lazada] = laz },
        };
        db.Skus.AddRange(
            S("NGB-SRM-01", "Sữa rửa mặt dịu nhẹ 150ml", "NGB", 200000, 100000, 5000, 8000, 12000, 6000, 1200, 420, 380, 160, 0.03),
            S("NGB-SER-02", "Serum Vitamin C 30ml", "NGB", 320000, 150000, 6000, 8000, 22000, 10000, 800, 260, 310, 90, 0.04),
            S("NGB-KCN-03", "Kem chống nắng SPF50", "NGB", 180000, 95000, 5000, 8000, 14000, 8000, 1500, 510, 290, 210, 0.02),
            S("NGB-SON-04", "Son kem lì Velvet", "NGB", 120000, 62000, 4000, 7000, 10000, 5000, 2000, 640, 720, 150, 0.05),
            S("NGB-TON-05", "Toner cân bằng 200ml", "NGB", 150000, 98000, 5000, 8000, 9000, 6000, 600, 180, 90, 70, 0.03),
            S("NGA-AOT-01", "Áo thun cotton basic", "NGA", 159000, 72000, 3000, 9000, 11000, 6000, 2500, 820, 950, 260, 0.06),
            S("NGA-QJE-02", "Quần jean ống suông", "NGA", 389000, 190000, 5000, 12000, 30000, 15000, 700, 210, 180, 95, 0.08),
            S("NGA-VAY-03", "Váy hoa midi", "NGA", 299000, 150000, 5000, 10000, 26000, 12000, 450, 160, 240, 60, 0.09),
            S("NGA-SMI-04", "Sơ mi linen nam", "NGA", 279000, 130000, 4000, 10000, 18000, 9000, 900, 300, 150, 140, 0.05),
            S("NGA-TUI-05", "Túi tote canvas", "NGA", 99000, 52000, 3000, 8000, 9000, 4000, 1100, 380, 410, 120, 0.04));

        string[] months = ["T6", "T7", "T8", "T9", "T10", "T11"];
        var rev = new Dictionary<string, double[]> { [Shopee] = [610, 645, 700, 690, 760, 802], [TikTok] = [480, 560, 620, 700, 780, 845], [Lazada] = [240, 250, 238, 260, 275, 281] };
        var pro = new Dictionary<string, double[]> { [Shopee] = [92, 97, 104, 99, 112, 116], [TikTok] = [61, 70, 78, 86, 94, 99], [Lazada] = [38, 39, 36, 41, 43, 44] };
        for (var i = 0; i < months.Length; i++)
            foreach (var p in All)
                db.MonthlyStats.Add(new MonthlyStat { CompanyId = companyId, Order = i, Month = months[i], Platform = p, Revenue = rev[p][i], Profit = pro[p][i] });

        double[] forecast = [58, 61, 63, 66, 68, 70];
        double?[] actual = [55, 60, 65, 64, 69, null];
        for (var i = 0; i < forecast.Length; i++)
            db.TrackingPoints.Add(new TrackingPoint { CompanyId = companyId, Week = i + 1, Forecast = forecast[i], Actual = actual[i] });

        var company = await db.Companies.FindAsync(companyId);
        if (company is not null) { company.DataFile = SampleFileName; company.DataUpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync();
        await new Services.ShopService(db).AssignToShopsAsync(companyId, await db.Skus.Where(s => s.CompanyId == companyId).ToListAsync());
    }
}
