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
        g.MapPost("/upload", async (IFormFile file, bool? dryRun, ClaimsPrincipal u, AppDbContext db) =>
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

            var industries = await db.Industries.Where(i => i.CompanyId == cid).Select(i => i.Code).ToListAsync();
            var result = SkuImporter.Import(table, cid, industries);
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

        // File CSV mẫu (UTF-8 BOM để Excel đọc đúng tiếng Việt). Có dữ liệu hiện tại nếu đã có SKU.
        g.MapGet("/template", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var code = (await db.Companies.FindAsync(cid))!.Code;
            var skus = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid).OrderBy(s => s.Id).ToListAsync();
            var sb = new StringBuilder(SkuImporter.TemplateHeader).Append('\n');
            foreach (var s in skus)
                foreach (var p in Platforms.All)
                    sb.AppendJoin(',', Platforms.Names[p], $"{code}-{s.Industry}-{p}-001", s.Code, Csv(s.Name), s.Industry, s.Price, s.Cost,
                        s.Ship, s.Pack, s.Ads, s.Voucher, s.Stock, s.Inbound, s.SoldOn(p), s.ReturnRate, s.CancelRate).Append('\n');
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return Results.File(bytes, "text/csv; charset=utf-8", "mau-du-lieu-platform-shock.csv");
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
}
