using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Api.Endpoints;

/// <summary>Bước 4 (M3) – Nhập dữ liệu kinh doanh: tải Excel/CSV, file mẫu, dữ liệu mẫu.</summary>
public static class DataEndpoints
{
    public const long MaxUploadBytes = 20 * 1024 * 1024; // 20MB như UI

    public static void MapDataEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/data").WithTags("Data").RequireAuthorization();

        // Tải file CSV/XLSX → chuẩn hóa cột → gộp theo SKU → upsert vào DB.
        // ?dryRun=true: chỉ xem trước kết quả chuẩn hóa, không ghi DB.
        g.MapPost("/upload", async (IFormFile file, bool? dryRun, ClaimsPrincipal u, AppDbContext db, ShopService shops) =>
        {
            if (file.Length == 0) return Results.Problem("File rỗng.", statusCode: 400);
            if (file.Length > MaxUploadBytes) return Results.Problem("File vượt quá 20MB.", statusCode: 413);

            var cid = u.CompanyId();
            List<string[]> table;
            try
            {
                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                ms.Position = 0;
                table = TableReader.Read(ms, file.FileName);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
            {
                return Results.Problem(ex.Message, statusCode: 400);
            }

            var industries = await db.Industries.Where(i => i.CompanyId == cid).ToDictionaryAsync(i => i.Code, i => i.Name);
            var result = SkuImporter.Import(table, cid, industries.Keys.ToList(), industries);
            if (result.MissingRequired.Count > 0 || result.Skus.Count == 0)
                return Results.UnprocessableEntity(new
                {
                    message = "Dữ liệu chưa đủ để phân tích.",
                    result.MissingRequired, result.Warnings, result.Mapping, result.RowsRead,
                });

            if (dryRun != true)
            {
                var existing = await db.Skus.Where(s => s.CompanyId == cid).ToDictionaryAsync(s => s.Code, StringComparer.OrdinalIgnoreCase);
                foreach (var s in result.Skus)
                {
                    if (existing.TryGetValue(s.Code, out var old))
                    {
                        // Cập nhật toàn bộ thông số, giữ nguyên Id
                        s.Id = old.Id;
                        db.Entry(old).CurrentValues.SetValues(s);
                        old.Sold = s.Sold;
                    }
                    else db.Skus.Add(s);
                }
                var c = await db.Companies.FindAsync(cid);
                c!.DataFile = Path.GetFileName(file.FileName);
                c.DataUpdatedAt = DateTime.UtcNow;
                db.Log(cid, $"Tải lên dữ liệu: {c.DataFile} ({result.Skus.Count} SKU)");
                await db.SaveChangesAsync();
                // File nhiều sàn của cả công ty → phân bổ SKU vào các shop đã khai báo
                var codes = result.Skus.Select(s => s.Code).ToList();
                await shops.AssignToShopsAsync(cid, await db.Skus.Where(s => s.CompanyId == cid && codes.Contains(s.Code)).ToListAsync());
            }

            return Results.Ok(new
            {
                fileName = file.FileName,
                rowsRead = result.RowsRead,
                skus = result.Skus.Count,
                saved = dryRun != true,
                mapping = result.Mapping,
                mappedColumns = $"{result.Mapping.Count}/{table[0].Length} cột đã khớp",
                warnings = result.Warnings,
            });
        }).DisableAntiforgery();

        // File mẫu (CSV UTF-8 BOM hoặc Excel .xlsx). Có dữ liệu hiện tại nếu đã có SKU; chưa có thì 2 dòng ví dụ.
        // ?shopId= : file mẫu riêng cho một shop (chỉ các SKU của shop đó, đúng sàn/mã shop).
        g.MapGet("/template", async (int? shopId, string? format, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var company = await db.Companies.Include(c => c.Shops).AsNoTracking().FirstAsync(c => c.Id == cid);
            var rows = new List<IReadOnlyList<object?>> { SkuImporter.TemplateHeader.Split(',') };
            var name = "mau-du-lieu-platform-shock";
            if (shopId is { } sid)
            {
                var shop = company.Shops.FirstOrDefault(s => s.Id == sid);
                if (shop is null) return Results.NotFound();
                var code = shop.CodeFor(company.Code);
                name = "mau-du-lieu-" + code;
                var listing = await db.ShopSkus.AsNoTracking().Where(x => x.ShopId == sid).ToDictionaryAsync(x => x.SkuCode);
                var skus = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid && listing.Keys.Contains(s.Code)).OrderBy(s => s.Id).ToListAsync();
                foreach (var s in skus)
                {
                    var l = listing[s.Code];
                    rows.Add(Row(Platforms.Names[shop.Platform], code, s, l.Price, l.Stock, l.Sold, l.PlatformSku));
                }
                if (skus.Count == 0) rows.AddRange(Examples(Platforms.Names[shop.Platform], code, shop.Industries.FirstOrDefault() ?? "NGA"));
            }
            else
            {
                var skus = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid).OrderBy(s => s.Id).ToListAsync();
                var firstShop = Platforms.All.ToDictionary(p => p, p => company.Shops.Where(s => s.Platform == p).OrderBy(s => s.Seq).FirstOrDefault());
                foreach (var s in skus)
                    foreach (var p in Platforms.All)
                        rows.Add(Row(Platforms.Names[p], firstShop[p]?.CodeFor(company.Code) ?? $"{company.Code}-{p}-001", s, s.Price, s.Stock, s.SoldOn(p), ""));
                if (skus.Count == 0) rows.AddRange(Examples(Platforms.Names[Platforms.Shopee], $"{company.Code}-SHO-001", "NGA"));
            }

            if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
                return Results.File(XlsxWriter.Write(rows), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name + ".xlsx");
            var sb = new StringBuilder();
            foreach (var r in rows) sb.AppendJoin(',', r.Select(v => Csv(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""))).Append('\n');
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", name + ".csv");
        });

        // Dùng dữ liệu mẫu (có gắn nhãn mô phỏng) – thay thế toàn bộ SKU hiện có.
        g.MapPost("/sample", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            await SeedData.LoadSampleDataAsync(db, cid);
            db.Log(cid, "Dùng dữ liệu mẫu");
            await db.SaveChangesAsync();
            return Results.Ok(new { fileName = SeedData.SampleFileName, skus = await db.Skus.CountAsync(s => s.CompanyId == cid), simulated = true });
        });

        // Cột chuẩn + các tên cột được nhận diện (bảng "Chuẩn hóa dữ liệu giữa các sàn")
        g.MapGet("/mapping", () => Results.Ok(SkuImporter.Aliases.Select(a => new { field = a.Key, aliases = a.Value, required = SkuImporter.Required.Contains(a.Key) })));
    }

    static string Csv(string v) => v.Contains(',') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    // Cột theo SkuImporter.TemplateHeader
    static object?[] Row(string platform, string shopCode, Sku s, double price, int stock, int sold, string platformSku) =>
        [platform, shopCode, s.Code, s.Name, s.Industry, price, s.Cost, s.Ship, s.Pack, s.Ads, s.Voucher, stock, s.Inbound, sold, s.ReturnRate, s.CancelRate, platformSku];

    static IEnumerable<object?[]> Examples(string platform, string shopCode, string industry) =>
    [
        [platform, shopCode, $"{industry}-VD-01", "Sản phẩm ví dụ 1 (xóa dòng này)", industry, 200000, 100000, 8000, 5000, 12000, 6000, 500, 0, 120, 0.03, 0.01, ""],
        [platform, shopCode, $"{industry}-VD-02", "Sản phẩm ví dụ 2 (xóa dòng này)", industry, 150000, 70000, 8000, 4000, 9000, 5000, 300, 0, 80, 0.02, 0.01, ""],
    ];
}
