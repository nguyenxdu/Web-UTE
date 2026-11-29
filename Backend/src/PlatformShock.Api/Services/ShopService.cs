using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Api.Services;

/// <summary>
/// Gian hàng và dữ liệu theo gian hàng:
///  - Khai báo / sửa / xóa shop (mã shop = mã công ty – mã sàn – STT).
///  - Nhập file dữ liệu riêng từng shop → cập nhật danh mục SKU tổng hợp + bảng SKU theo shop.
///  - Dữ liệu nhập cho cả công ty (file nhiều sàn / dữ liệu mẫu) được phân bổ vào shop phù hợp.
/// Sản lượng tổng của SKU trên một sàn = tổng sản lượng ở các shop của sàn đó.
/// </summary>
public sealed class ShopService(AppDbContext db)
{
    public const int MaxShopsPerPlatform = 20;

    public static object View(Shop s, string companyCode, IReadOnlyDictionary<string, string> industryNames) => new
    {
        s.Id, code = s.CodeFor(companyCode), s.Platform, platformName = Platforms.Names[s.Platform], s.Seq, s.Name, s.Type, s.IsNew,
        industries = s.Industries,
        industryNames = s.Industries.Select(c => industryNames.GetValueOrDefault(c, c)).ToList(),
        dataFile = s.DataFileName, dataSkus = s.DataSkus, s.DataUpdatedAt,
        status = s.DataFileName is null ? "empty" : "uploaded",
    };

    /// <summary>Kiểm tra một shop gửi lên. Trả về thông báo lỗi hoặc null.</summary>
    public static string? Validate(ShopInput s)
    {
        if (!Platforms.IsValid(s.Platform?.ToUpperInvariant())) return $"Sàn không hợp lệ: {s.Platform} (SHO/TTK/LAZ).";
        if (s.Type is not null && !ShopTypes.IsValid(s.Type)) return "Loại shop là 'mall' hoặc 'normal'.";
        if (s.Industries is null || s.Industries.Count(x => !string.IsNullOrWhiteSpace(x)) == 0) return "Mỗi shop cần chọn ít nhất một ngành hàng.";
        return null;
    }

    /// <summary>Đổi danh sách tên/mã ngành thành mã ngành; tạo ngành mới nếu là tên chưa có.</summary>
    public List<string> ResolveIndustries(Company c, IEnumerable<string> items)
    {
        var codes = new List<string>();
        foreach (var raw in items.Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var ind = c.Industries.FirstOrDefault(i => i.Code.Equals(raw, StringComparison.OrdinalIgnoreCase))
                      ?? c.Industries.FirstOrDefault(i => i.Name.Equals(raw, StringComparison.OrdinalIgnoreCase))
                      ?? c.Industries.FirstOrDefault(i => i.Category.Equals(raw, StringComparison.OrdinalIgnoreCase));
            if (ind is null)
            {
                ind = new Industry { Code = NextIndustryCode(c), Name = raw.Length > 100 ? raw[..100] : raw, Category = Categories.Guess(raw) };
                c.Industries.Add(ind);
                db.Log(c.Id, $"Thêm ngành hàng {ind.Code} – {ind.Name}");
            }
            if (!codes.Contains(ind.Code)) codes.Add(ind.Code);
        }
        return codes;
    }

    public static string NextIndustryCode(Company c)
    {
        for (var k = 0; ; k++)
        {
            var code = k < 26 ? "NG" + (char)('A' + k) : $"N{k:00}";
            if (c.Industries.All(x => x.Code != code)) return code;
        }
    }

    public static string DefaultName(Company c, string platform, int seq) => $"{c.Name} {Platforms.Names[platform]} {seq}";

    /// <summary>Thêm một shop mới (STT tiếp theo trên sàn).</summary>
    public Shop Add(Company c, ShopInput input)
    {
        var p = input.Platform.ToUpperInvariant();
        var seq = c.Shops.Where(s => s.Platform == p).Select(s => s.Seq).DefaultIfEmpty(0).Max() + 1;
        var shop = new Shop
        {
            CompanyId = c.Id, Platform = p, Seq = seq,
            Name = string.IsNullOrWhiteSpace(input.Name) ? DefaultName(c, p, seq) : input.Name.Trim(),
            Type = input.Type ?? ShopTypes.Normal, IsNew = input.IsNew ?? false,
            Industries = ResolveIndustries(c, input.Industries ?? []),
        };
        c.Shops.Add(shop);
        return shop;
    }

    public void Update(Company c, Shop shop, ShopInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Name)) shop.Name = input.Name.Trim();
        if (input.Type is not null) shop.Type = input.Type;
        if (input.IsNew is not null) shop.IsNew = input.IsNew.Value;
        if (input.Industries is not null) shop.Industries = ResolveIndustries(c, input.Industries);
    }

    /// <summary>Xóa shop cùng dữ liệu SKU theo shop; SKU không còn bán ở shop nào bị xóa khỏi danh mục.</summary>
    public async Task RemoveAsync(Company c, Shop shop)
    {
        await ClearShopDataAsync(c.Id, shop);
        c.Shops.Remove(shop);
        db.Shops.Remove(shop);
    }

    // ------------------------------------------------------------------
    // Dữ liệu theo shop
    // ------------------------------------------------------------------

    public sealed record ShopImport(ImportResult Result, int Saved);

    /// <summary>Nhập file của một shop: mọi dòng tính cho sàn của shop đó.</summary>
    public async Task<ShopImport> ImportShopFileAsync(Company c, Shop shop, string fileName, byte[] bytes, bool dryRun)
    {
        var table = TableReader.Read(new MemoryStream(bytes), fileName);
        var names = c.Industries.ToDictionary(i => i.Code, i => i.Name);
        var fallback = shop.Industries.FirstOrDefault();
        var result = SkuImporter.Import(table, c.Id, c.Industries.Select(i => i.Code).ToList(), names, shop.Platform, fallback);
        if (dryRun || result.MissingRequired.Count > 0 || result.Skus.Count == 0) return new ShopImport(result, 0);

        var codes = result.Skus.Select(s => s.Code).ToList();
        var existing = await db.Skus.Where(s => s.CompanyId == c.Id).ToDictionaryAsync(s => s.Code, StringComparer.OrdinalIgnoreCase);
        // Dữ liệu cũ của shop được thay hoàn toàn bằng file mới
        var oldRows = await db.ShopSkus.Where(x => x.ShopId == shop.Id).ToListAsync();
        db.ShopSkus.RemoveRange(oldRows);

        foreach (var s in result.Skus)
        {
            var sold = s.SoldOn(shop.Platform);
            if (existing.TryGetValue(s.Code, out var m))
            {
                // Thông tin chi phí là của sản phẩm nội bộ → cập nhật theo file mới nhất
                m.Name = s.Name; m.Industry = s.Industry; m.Price = s.Price; m.Cost = s.Cost; m.Pack = s.Pack; m.Ship = s.Ship;
                m.Ads = s.Ads; m.Voucher = s.Voucher; m.Inbound = s.Inbound; m.ReturnRate = s.ReturnRate; m.CancelRate = s.CancelRate;
            }
            else
            {
                s.Sold = Platforms.All.ToDictionary(p => p, _ => 0);
                db.Skus.Add(s);
                existing[s.Code] = s;
            }
            db.ShopSkus.Add(new ShopSku
            {
                CompanyId = c.Id, ShopId = shop.Id, SkuCode = existing[s.Code].Code, Price = s.Price, Stock = s.Stock, Sold = sold,
                PlatformSku = result.PlatformSkus.GetValueOrDefault(s.Code, ""),
            });
        }
        shop.DataFileName = Path.GetFileName(fileName);
        shop.DataFile = bytes;
        shop.DataSkus = result.Skus.Count;
        shop.DataUpdatedAt = DateTime.UtcNow;
        c.DataFile = shop.DataFileName;
        c.DataUpdatedAt = shop.DataUpdatedAt;
        await db.SaveChangesAsync();

        var affected = oldRows.Select(r => r.SkuCode).Concat(codes).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await RecomputeAsync(c.Id, affected);
        return new ShopImport(result, result.Skus.Count);
    }

    /// <summary>Xóa file + dữ liệu SKU của shop.</summary>
    public async Task ClearShopDataAsync(int companyId, Shop shop)
    {
        var rows = await db.ShopSkus.Where(x => x.ShopId == shop.Id).ToListAsync();
        db.ShopSkus.RemoveRange(rows);
        shop.DataFileName = null; shop.DataFile = null; shop.DataSkus = 0; shop.DataUpdatedAt = null;
        await db.SaveChangesAsync();
        await RecomputeAsync(companyId, rows.Select(r => r.SkuCode).ToList(), removeOrphans: true);
    }

    /// <summary>
    /// Tính lại sản lượng/tồn kho tổng của SKU từ dữ liệu theo shop.
    /// removeOrphans: SKU không còn ở shop nào (do xóa file/shop) bị xóa khỏi danh mục.
    /// </summary>
    public async Task RecomputeAsync(int companyId, IReadOnlyCollection<string> skuCodes, bool removeOrphans = false)
    {
        if (skuCodes.Count == 0) return;
        var skus = await db.Skus.Where(s => s.CompanyId == companyId && skuCodes.Contains(s.Code)).ToListAsync();
        var rows = await db.ShopSkus.Where(x => x.CompanyId == companyId && skuCodes.Contains(x.SkuCode)).ToListAsync();
        var shopPlatform = await db.Shops.Where(s => s.CompanyId == companyId).ToDictionaryAsync(s => s.Id, s => s.Platform);
        foreach (var s in skus)
        {
            var mine = rows.Where(r => r.SkuCode.Equals(s.Code, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0)
            {
                if (removeOrphans) db.Skus.Remove(s);
                continue;
            }
            s.Sold = Platforms.All.ToDictionary(p => p, p => mine.Where(r => shopPlatform.GetValueOrDefault(r.ShopId) == p).Sum(r => r.Sold));
            s.Stock = mine.Sum(r => r.Stock);
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Phân bổ SKU (nhập cho cả công ty hoặc dữ liệu mẫu) vào shop: mỗi sàn có sản lượng → shop cùng sàn
    /// bán ngành của SKU (nếu không có thì shop đầu tiên của sàn). Tồn kho chia theo tỷ lệ sản lượng.
    /// Sản lượng tổng của SKU giữ nguyên như file.
    /// </summary>
    public async Task AssignToShopsAsync(int companyId, IReadOnlyCollection<Sku> skus)
    {
        var shops = await db.Shops.Where(s => s.CompanyId == companyId).OrderBy(s => s.Platform).ThenBy(s => s.Seq).ToListAsync();
        if (shops.Count == 0 || skus.Count == 0) return;
        var codes = skus.Select(s => s.Code).ToList();
        db.ShopSkus.RemoveRange(await db.ShopSkus.Where(x => x.CompanyId == companyId && codes.Contains(x.SkuCode)).ToListAsync());
        foreach (var s in skus)
        {
            var total = Math.Max(1, s.Sold.Values.Sum());
            foreach (var p in Platforms.All.Where(p => s.SoldOn(p) > 0))
            {
                var shop = shops.FirstOrDefault(x => x.Platform == p && x.Industries.Contains(s.Industry)) ?? shops.FirstOrDefault(x => x.Platform == p);
                if (shop is null) continue;
                db.ShopSkus.Add(new ShopSku
                {
                    CompanyId = companyId, ShopId = shop.Id, SkuCode = s.Code, Price = s.Price, Sold = s.SoldOn(p),
                    Stock = (int)Math.Round((double)s.Stock * s.SoldOn(p) / total),
                });
            }
        }
        await db.SaveChangesAsync();
        foreach (var shop in shops)
            shop.DataSkus = await db.ShopSkus.CountAsync(x => x.ShopId == shop.Id);
        await db.SaveChangesAsync();
    }
}
