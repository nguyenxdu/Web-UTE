using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Quản lý SKU. Hai chế độ hiển thị:
///  - catalog: danh mục SKU tổng hợp – mỗi sản phẩm nội bộ một dòng, kể cả khi bán trên nhiều sàn/shop.
///  - shop: SKU theo gian hàng – một sản phẩm xuất hiện ở nhiều shop với giá bán, tồn kho, mã trên sàn riêng.
/// Lọc theo sàn (SKU thuộc các shop của sàn), theo shop, ngành, từ khóa. Liên kết SKU = đối chiếu sản phẩm giữa các shop.
/// </summary>
public static class SkuEndpoints
{
    public static void MapSkuEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/skus").WithTags("SKU").RequireAuthorization();

        g.MapGet("/", async (string? q, string? industry, string? platform, int? shopId, string? mode, ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok(await QueryAsync(db, u.CompanyId(), q, industry, platform, shopId, mode)));

        // Tải xuống danh mục theo bộ lọc hiện tại (CSV hoặc Excel)
        g.MapGet("/export", async (string? q, string? industry, string? platform, int? shopId, string? mode, string? format, ClaimsPrincipal u, AppDbContext db) =>
        {
            var byShop = mode == "shop";
            var data = await QueryAsync(db, u.CompanyId(), q, industry, platform, shopId, mode);
            var rows = new List<IReadOnlyList<object?>>();
            if (byShop)
            {
                rows.Add(["ma_shop", "san", "sku", "ten_san_pham", "ma_tren_san", "gia_ban", "gia_von", "ton_kho", "so_luong_ban"]);
                rows.AddRange(((IEnumerable<ShopRow>)data).Select(r => (IReadOnlyList<object?>)[r.ShopCode, Platforms.Names[r.Platform], r.Code, r.Name, r.PlatformSku, r.Price, r.Cost, r.Stock, r.Sold]));
            }
            else
            {
                rows.Add(["sku", "ten_san_pham", "nganh", "gia_ban", "gia_von", "ton_kho", "ban_shopee", "ban_tiktok", "ban_lazada", "gian_hang"]);
                rows.AddRange(((IEnumerable<CatalogRow>)data).Select(r => (IReadOnlyList<object?>)[r.Code, r.Name, r.Industry, r.Price, r.Cost, r.Stock,
                    r.Sold.GetValueOrDefault("SHO"), r.Sold.GetValueOrDefault("TTK"), r.Sold.GetValueOrDefault("LAZ"), string.Join(" ", r.Shops)]));
            }
            var name = "danh-muc-sku" + (byShop ? "-theo-gian-hang" : "");
            if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
                return Results.File(XlsxWriter.Write(rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
            var sb = new StringBuilder();
            foreach (var r in rows) sb.AppendJoin(',', r.Select(v => Csv(Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""))).Append('\n');
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", name + ".csv");
        });

        g.MapGet("/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
            await Find(db, u.CompanyId(), code) is { } s ? Results.Ok(s) : Results.NotFound());

        // ---- Liên kết SKU: sản phẩm nội bộ ↔ listing trên từng shop (mã trên sàn, giá, tồn) ----
        g.MapGet("/{code}/links", async (string code, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var s = await Find(db, cid, code);
            if (s is null) return Results.NotFound();
            var co = await CompanyEndpoints.LoadAsync(db, cid);
            var rows = await db.ShopSkus.AsNoTracking().Where(x => x.CompanyId == cid && x.SkuCode == s.Code).ToListAsync();
            return Results.Ok(new
            {
                sku = s.Code, name = s.Name,
                links = rows.Select(r => co.Shops.FirstOrDefault(x => x.Id == r.ShopId) is { } sh
                    ? new { shopId = sh.Id, shopCode = sh.CodeFor(co.Code), shopName = sh.Name, platform = sh.Platform, r.PlatformSku, r.Price, r.Stock, r.Sold }
                    : null).Where(x => x is not null),
            });
        });

        g.MapPut("/{code}/links", async (string code, SkuLinkRequest req, ClaimsPrincipal u, AppDbContext db, ShopService shops) =>
        {
            var cid = u.CompanyId();
            var s = await Find(db, cid, code);
            if (s is null) return Results.NotFound();
            var shop = await db.Shops.FirstOrDefaultAsync(x => x.Id == req.ShopId && x.CompanyId == cid);
            if (shop is null) return Results.Problem("Gian hàng không tồn tại.", statusCode: 400);
            var row = await db.ShopSkus.FirstOrDefaultAsync(x => x.ShopId == shop.Id && x.SkuCode == s.Code);
            if (row is null) db.ShopSkus.Add(row = new ShopSku { CompanyId = cid, ShopId = shop.Id, SkuCode = s.Code, Price = s.Price });
            row.PlatformSku = req.PlatformSku?.Trim() ?? row.PlatformSku;
            if (req.Price is { } p) row.Price = p;
            if (req.Stock is { } st) row.Stock = st;
            if (req.Sold is { } so) row.Sold = so;
            db.Log(cid, $"Liên kết SKU {s.Code} với gian hàng {shop.Platform}-{shop.Seq:000}");
            await db.SaveChangesAsync();
            shop.DataSkus = await db.ShopSkus.CountAsync(x => x.ShopId == shop.Id);
            await db.SaveChangesAsync();
            await shops.RecomputeAsync(cid, [s.Code]);
            return Results.Ok(new { s.Code, shopId = shop.Id, row.PlatformSku, row.Price, row.Stock, row.Sold });
        });

        g.MapDelete("/{code}/links/{shopId:int}", async (string code, int shopId, ClaimsPrincipal u, AppDbContext db, ShopService shops) =>
        {
            var cid = u.CompanyId();
            var row = await db.ShopSkus.FirstOrDefaultAsync(x => x.CompanyId == cid && x.ShopId == shopId && x.SkuCode == code);
            if (row is null) return Results.NotFound();
            if (await db.ShopSkus.CountAsync(x => x.CompanyId == cid && x.SkuCode == code) <= 1)
                return Results.Problem("SKU cần còn ít nhất một gian hàng – hãy xóa SKU nếu ngừng kinh doanh.", statusCode: 400);
            db.ShopSkus.Remove(row);
            db.Log(cid, $"Bỏ liên kết SKU {code} khỏi gian hàng");
            await db.SaveChangesAsync();
            var shop = await db.Shops.FirstAsync(x => x.Id == shopId);
            shop.DataSkus = await db.ShopSkus.CountAsync(x => x.ShopId == shopId);
            await db.SaveChangesAsync();
            await shops.RecomputeAsync(cid, [code]);
            return Results.NoContent();
        });

        g.MapPost("/", async (SkuRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            if (await Validate(db, cid, req) is { } err) return err;
            if (await Find(db, cid, req.Code) is not null)
                return Results.Problem($"SKU {req.Code} đã tồn tại.", statusCode: StatusCodes.Status409Conflict);
            var s = new Sku { CompanyId = cid };
            Apply(s, req);
            db.Skus.Add(s);
            db.Log(cid, $"Thêm SKU {s.Code}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/skus/{s.Code}", s);
        });

        g.MapPut("/{code}", async (string code, SkuRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var s = await Find(db, cid, code);
            if (s is null) return Results.NotFound();
            if (await Validate(db, cid, req) is { } err) return err;
            if (!req.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
                return Results.Problem("Không đổi được mã SKU – hãy tạo SKU mới.", statusCode: 400);
            var hasShops = await db.ShopSkus.AnyAsync(x => x.CompanyId == cid && x.SkuCode == s.Code);
            var (sold, stock) = (s.Sold, s.Stock);
            Apply(s, req);
            // SKU đã có dữ liệu theo shop: sản lượng/tồn kho tổng tính từ các shop, không ghi đè
            if (hasShops && req.Sold is null) { s.Sold = sold; s.Stock = stock; }
            db.Log(cid, $"Cập nhật SKU {s.Code}");
            await db.SaveChangesAsync();
            return Results.Ok(s);
        });

        g.MapDelete("/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var s = await Find(db, cid, code);
            if (s is null) return Results.NotFound();
            db.ShopSkus.RemoveRange(await db.ShopSkus.Where(x => x.CompanyId == cid && x.SkuCode == s.Code).ToListAsync());
            db.Skus.Remove(s);
            db.Log(cid, $"Xóa SKU {s.Code}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    public sealed record CatalogRow(
        string Code, string Name, string Industry, double Price, double Cost, double Pack, double Ship, double Ads, double Voucher,
        int Stock, int Inbound, double ReturnRate, double CancelRate, Dictionary<string, int> Sold, bool LowStock, bool HighReturn,
        List<string> Shops, List<string> Platforms);

    public sealed record ShopRow(
        string Code, string Name, string Industry, int ShopId, string ShopCode, string ShopName, string Platform,
        string PlatformSku, double Price, double Cost, int Stock, int Sold);

    /// <summary>Lọc danh mục. Trả về danh sách CatalogRow (mode=catalog) hoặc ShopRow (mode=shop).</summary>
    static async Task<object> QueryAsync(AppDbContext db, int cid, string? q, string? industry, string? platform, int? shopId, string? mode)
    {
        var co = await CompanyEndpoints.LoadAsync(db, cid);
        var skus = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid).OrderBy(s => s.Id).ToListAsync();
        var listing = await db.ShopSkus.AsNoTracking().Where(x => x.CompanyId == cid).ToListAsync();
        var shops = co.Shops.ToDictionary(s => s.Id);
        var term = q?.Trim().ToLowerInvariant();
        var plat = Platforms.IsValid(platform) ? platform : null;

        bool KeepSku(Sku s) =>
            (string.IsNullOrEmpty(industry) || industry == "ALL" || s.Industry == industry) &&
            (string.IsNullOrEmpty(term) || (s.Code + " " + s.Name).ToLowerInvariant().Contains(term));
        bool KeepRow(ShopSku r) =>
            shops.TryGetValue(r.ShopId, out var sh) && (shopId is null || r.ShopId == shopId) && (plat is null || sh.Platform == plat);

        if (mode == "shop")
        {
            var byCode = skus.ToDictionary(s => s.Code, StringComparer.OrdinalIgnoreCase);
            return listing.Where(KeepRow)
                .Where(r => byCode.TryGetValue(r.SkuCode, out var s) && KeepSku(s))
                .OrderBy(r => Array.IndexOf(Platforms.All, shops[r.ShopId].Platform)).ThenBy(r => shops[r.ShopId].Seq).ThenBy(r => r.SkuCode)
                .Select(r =>
                {
                    var s = byCode[r.SkuCode]; var sh = shops[r.ShopId];
                    return new ShopRow(s.Code, s.Name, s.Industry, sh.Id, sh.CodeFor(co.Code), sh.Name, sh.Platform, r.PlatformSku, r.Price, s.Cost, r.Stock, r.Sold);
                }).ToList();
        }

        var rowsBySku = listing.GroupBy(r => r.SkuCode, StringComparer.OrdinalIgnoreCase).ToDictionary(gr => gr.Key, gr => gr.ToList(), StringComparer.OrdinalIgnoreCase);
        return skus.Where(KeepSku)
            .Where(s =>
            {
                if (shopId is null && plat is null) return true;
                if (rowsBySku.TryGetValue(s.Code, out var rs) && rs.Any(KeepRow)) return true;
                // SKU chưa phân bổ vào shop: lọc theo sàn bằng sản lượng
                return shopId is null && plat is not null && !rowsBySku.ContainsKey(s.Code) && s.SoldOn(plat) > 0;
            })
            .Select(s =>
            {
                var rs = rowsBySku.GetValueOrDefault(s.Code) ?? [];
                var shopCodes = rs.Where(r => shops.ContainsKey(r.ShopId)).Select(r => shops[r.ShopId].CodeFor(co.Code)).Order().ToList();
                var plats = Platforms.All.Where(p => s.SoldOn(p) > 0 || rs.Any(r => shops.TryGetValue(r.ShopId, out var sh) && sh.Platform == p)).ToList();
                return new CatalogRow(s.Code, s.Name, s.Industry, s.Price, s.Cost, s.Pack, s.Ship, s.Ads, s.Voucher, s.Stock, s.Inbound,
                    s.ReturnRate, s.CancelRate, s.Sold, s.Stock < s.Sold.Values.Sum(), s.ReturnRate > 0.07, shopCodes, plats);
            }).ToList();
    }

    static string Csv(string v) => v.Contains(',') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    static Task<Sku?> Find(AppDbContext db, int companyId, string code) =>
        db.Skus.FirstOrDefaultAsync(s => s.CompanyId == companyId && s.Code == code);

    static async Task<IResult?> Validate(AppDbContext db, int companyId, SkuRequest req)
    {
        if (!await db.Industries.AnyAsync(i => i.CompanyId == companyId && i.Code == req.Industry))
            return Results.Problem($"Ngành {req.Industry} chưa được khai báo.", statusCode: StatusCodes.Status400BadRequest);
        if (req.Sold is not null && Platforms.UpperKeys(req.Sold)!.Any(kv => !Platforms.IsValid(kv.Key) || kv.Value < 0))
            return Results.Problem("Sold chỉ nhận khóa SHO/TTK/LAZ với giá trị ≥ 0.", statusCode: StatusCodes.Status400BadRequest);
        return null;
    }

    static void Apply(Sku s, SkuRequest r)
    {
        s.Code = r.Code.Trim(); s.Name = r.Name.Trim(); s.Industry = r.Industry;
        s.Price = r.Price; s.Cost = r.Cost; s.Pack = r.Pack; s.Ship = r.Ship; s.Ads = r.Ads; s.Voucher = r.Voucher;
        s.Stock = r.Stock; s.Inbound = r.Inbound; s.ReturnRate = r.ReturnRate; s.CancelRate = r.CancelRate;
        s.Sold = Platforms.All.ToDictionary(p => p, p => Platforms.UpperKeys(r.Sold)?.GetValueOrDefault(p) ?? 0);
    }
}
