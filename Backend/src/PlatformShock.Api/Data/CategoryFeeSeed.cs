using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Domain;
using static PlatformShock.Api.Domain.Platforms;

namespace PlatformShock.Api.Data;

/// <summary>
/// Biểu phí cố định tham khảo theo danh mục cấp 1 (đã gồm VAT): Shopee từ 23/05/2026 (Mall từ 29/05/2026),
/// TikTok Shop từ 03/07/2026 (Mall từ 03/08/2026). Lazada không công bố theo danh mục nên dùng khoảng chung.
/// Mức chính xác phụ thuộc danh mục cấp 3 – kiểm tra Seller Center. Kèm vài danh mục cấp 3 ví dụ và thay đổi sắp hiệu lực.
/// </summary>
public static class CategoryFeeSeed
{
    public const string SourceNote = "Mức tham khảo đã gồm VAT theo danh mục cấp 1: Shopee từ 23/05/2026 (Mall từ 29/05/2026), TikTok Shop từ 03/07/2026 (Mall từ 03/08/2026). " +
                                     "Lazada không công bố theo danh mục nên hiển thị khoảng chung. Mức chính xác phụ thuộc danh mục cấp 3 – kiểm tra Seller Center.";

    // Danh mục → (Shopee, Shopee Mall, TikTok, TikTok Mall) dạng "min-max" (%)
    static readonly (string Cat, string Sho, string ShoMall, string Ttk, string TtkMall)[] Table =
    [
        ("Vẻ đẹp", "17", "16.5-20.8", "9.5-16", "14.5-19.8"),
        ("Sức khỏe", "15.5-17", "18-20.8", "14-15.5", "16-18.8"),
        ("Thời trang, giày dép, túi xách", "14.5-16.5", "16-19.1", "14-15", "16-17.1"),
        ("Mẹ, em bé và các con", "10.5-16.5", "12.5-19.1", "14-15", "16.1-17.1"),
        ("Nhà cửa và sinh hoạt", "10-16", "14.5-19.1", "8.5-15", "10.5-18.1"),
        ("Thiết bị gia dụng", "7.5-13", "6.5-17.7", "6.5-12.5", "3.8-15.7"),
        ("Thực phẩm và đồ uống", "10-15", "12.5-19.1", "8.5-13.5", "11.7-16.7"),
        ("Chăm sóc thú cưng", "14", "16.7-17.1", "14", "16"),
        ("Thể thao và hoạt động ngoài trời", "13.5-16.5", "14.5-19.1", "12", "14"),
        ("Sách và văn phòng phẩm", "11-16", "15.5-18.7", "8.5-14", "13.5-16"),
        ("Điện thoại và máy tính bảng", "2-15", "2.5-3.8", "2-14", "2.5-16.7"),
        ("Máy tính xách tay và máy tính để bàn", "2-12", "3.8", "2-14", "2.5-16.7"),
        ("Phụ kiện điện thoại và máy tính", "2-15", "6.5-17.7", "2-14", "2.5-16.7"),
        ("Âm thanh", "10-12", "14.6-16.7", "2-14", "2.5-16.7"),
        ("Máy ảnh và máy bay không người lái", "7-13", "6.5-17.7", "2-14", "2.5-16.7"),
        ("Trò chơi và máy chơi game", "8.5-12", "10.5-16.7", "2-14", "2.5-16.7"),
        ("Các hạng mục khác", "1.5-17", "1.5-20.8", "14", "16"),
    ];

    static (double, double) R(string s)
    {
        var p = s.Split('-');
        var a = double.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture) / 100;
        return (a, p.Length > 1 ? double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) / 100 : a);
    }

    public static IEnumerable<CategoryFee> All()
    {
        var shoFrom = new DateOnly(2026, 5, 23); var shoMall = new DateOnly(2026, 5, 29);
        var ttkFrom = new DateOnly(2026, 7, 3); var ttkMall = new DateOnly(2026, 8, 3);
        for (var i = 0; i < Table.Length; i++)
        {
            var t = Table[i]; var code = $"L1-{i + 1:00}";
            CategoryFee F(string p, string type, string range, DateOnly eff)
            {
                var (a, b) = R(range);
                return new CategoryFee { Platform = p, ShopType = type, Code = code, Level = 1, Level1 = t.Cat, Path = t.Cat, MinRate = a, MaxRate = b, Effective = eff };
            }
            yield return F(Shopee, ShopTypes.Normal, t.Sho, shoFrom);
            yield return F(Shopee, ShopTypes.Mall, t.ShoMall, shoMall);
            yield return F(TikTok, ShopTypes.Normal, t.Ttk, ttkFrom);
            yield return F(TikTok, ShopTypes.Mall, t.TtkMall, ttkMall);
            yield return F(Lazada, ShopTypes.Normal, "3.3-4.4", new DateOnly(2026, 4, 1));
            yield return F(Lazada, ShopTypes.Mall, "5-12", new DateOnly(2026, 4, 1));
        }

        // Danh mục cấp 3 (ví dụ minh họa) – sàn cập nhật biểu phí tới cấp sản phẩm rất nhỏ
        CategoryFee L3(string p, string type, string code, string l1, string path, double rate, DateOnly eff, string status = "current") =>
            new() { Platform = p, ShopType = type, Code = code, Level = 3, Level1 = l1, Path = path, MinRate = rate, MaxRate = rate, Effective = eff, Status = status, Note = "Ví dụ minh họa" };
        yield return L3(Shopee, ShopTypes.Mall, "11424", "Âm thanh", "Điện tử > Âm thanh > Âm thanh tại nhà > Dàn âm thanh tại gia", 0.146, shoMall);
        yield return L3(Shopee, ShopTypes.Normal, "10012", "Vẻ đẹp", "Sắc đẹp > Chăm sóc da mặt > Sữa rửa mặt", 0.17, shoFrom);
        yield return L3(Shopee, ShopTypes.Normal, "10031", "Vẻ đẹp", "Sắc đẹp > Trang điểm > Son môi", 0.17, shoFrom);
        yield return L3(Shopee, ShopTypes.Mall, "10012", "Vẻ đẹp", "Sắc đẹp > Chăm sóc da mặt > Sữa rửa mặt", 0.185, shoMall);
        yield return L3(Shopee, ShopTypes.Normal, "20051", "Thời trang, giày dép, túi xách", "Thời trang nữ > Áo > Áo thun", 0.145, shoFrom);
        yield return L3(Shopee, ShopTypes.Normal, "20118", "Thời trang, giày dép, túi xách", "Thời trang nam > Quần > Quần jean", 0.165, shoFrom);
        yield return L3(TikTok, ShopTypes.Normal, "60110", "Vẻ đẹp", "Làm đẹp & Chăm sóc cá nhân > Chăm sóc da > Serum", 0.12, ttkFrom);
        yield return L3(TikTok, ShopTypes.Normal, "70210", "Thời trang, giày dép, túi xách", "Trang phục nữ > Váy > Váy midi", 0.15, ttkFrom);
        yield return L3(Lazada, ShopTypes.Normal, "1003", "Thời trang, giày dép, túi xách", "Thời trang > Túi xách > Túi tote", 0.044, new DateOnly(2026, 4, 1));

        // Thay đổi đã công bố, chưa hiệu lực
        var next = new DateOnly(2027, 1, 15);
        yield return new CategoryFee { Platform = Shopee, ShopType = ShopTypes.Normal, Code = "L1-01", Level = 1, Level1 = "Vẻ đẹp", Path = "Vẻ đẹp", MinRate = 0.18, MaxRate = 0.18, Effective = next, Status = "upcoming", Note = "Shopee điều chỉnh phí cố định ngành Vẻ đẹp" };
        yield return L3(Shopee, ShopTypes.Mall, "11424", "Âm thanh", "Điện tử > Âm thanh > Âm thanh tại nhà > Dàn âm thanh tại gia", 0.152, next, "upcoming");
        yield return L3(TikTok, ShopTypes.Normal, "70210", "Thời trang, giày dép, túi xách", "Trang phục nữ > Váy > Váy midi", 0.16, new DateOnly(2027, 2, 1), "upcoming");
    }

    /// <summary>Nạp bảng phí danh mục nếu DB chưa có (dữ liệu dùng chung, không thuộc doanh nghiệp nào).</summary>
    public static async Task EnsureAsync(AppDbContext db)
    {
        if (await db.CategoryFees.AnyAsync()) return;
        db.CategoryFees.AddRange(All());
        await db.SaveChangesAsync();
    }
}
