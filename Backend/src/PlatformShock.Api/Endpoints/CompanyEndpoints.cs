using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>Bước 2 (M2) – Thông tin doanh nghiệp, ngành hàng, số shop trên từng sàn, onboarding.</summary>
public static class CompanyEndpoints
{
    public const int MaxShopsPerPlatform = 20;

    public static void MapCompanyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/company").WithTags("Company").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            return Results.Ok(View(c));
        });

        g.MapPut("/", async (CompanyUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            c.Name = req.Name.Trim();
            c.Code = req.Code.ToUpperInvariant();
            if (req.Scale is not null) c.Scale = req.Scale;
            if (req.TaxCode is not null) c.TaxCode = req.TaxCode;
            db.Log(c.Id, "Cập nhật thông tin doanh nghiệp");
            await db.SaveChangesAsync();
            return Results.Ok(View(c));
        });

        // Danh sách gian hàng sinh từ mã công ty + ngành + sàn + STT (VD: ABC-NGB-SHO-001)
        g.MapGet("/shops", async (ClaimsPrincipal u, AppDbContext db) => Results.Ok(Shops(await LoadAsync(db, u.CompanyId()))));

        g.MapPost("/industries", async (IndustryRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var code = req.Code?.ToUpperInvariant() ?? NextIndustryCode(c);
            if (c.Industries.Any(x => x.Code == code))
                return Results.Problem($"Mã ngành {code} đã tồn tại.", statusCode: StatusCodes.Status409Conflict);
            if (ValidateShops(req.ShopCounts) is { } err) return err;
            var ind = new Industry { Code = code, Name = req.Name.Trim(), ShopCounts = NormalizeShops(req.ShopCounts) };
            c.Industries.Add(ind);
            db.Log(c.Id, $"Thêm ngành hàng {code} – {ind.Name}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/company/industries/{code}", ind);
        });

        g.MapPut("/industries/{code}", async (string code, IndustryRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var ind = c.Industries.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (ind is null) return Results.NotFound();
            if (ValidateShops(req.ShopCounts) is { } err) return err;
            ind.Name = req.Name.Trim();
            if (req.ShopCounts is not null) ind.ShopCounts = NormalizeShops(req.ShopCounts);
            db.Log(c.Id, $"Cập nhật ngành hàng {ind.Code}");
            await db.SaveChangesAsync();
            return Results.Ok(ind);
        });

        g.MapDelete("/industries/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var ind = c.Industries.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (ind is null) return Results.NotFound();
            if (c.Industries.Count <= 1) return Results.Problem("Cần ít nhất một ngành hàng.", statusCode: StatusCodes.Status400BadRequest);
            db.Industries.Remove(ind);
            db.Log(c.Id, $"Xóa ngành hàng {ind.Code} – {ind.Name}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // Onboarding: kết nối gian hàng (MVP: file mẫu) và hoàn tất – kiểm tra điều kiện từng bước như frontend.
        g.MapPut("/onboarding", async (OnboardingUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            if (req.Connected is { } conn)
            {
                c.Connected = conn;
                if (conn) db.Log(c.Id, "Kết nối gian hàng bằng file mẫu");
            }
            if (req.Onboarded == true)
            {
                var problems = new List<string>();
                if (string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Code)) problems.Add("Vui lòng nhập tên và mã công ty");
                if (!c.Industries.Any(i => i.ShopCounts.Values.Any(n => n > 0))) problems.Add("Chọn ít nhất một sàn đang hoạt động");
                if (!c.Connected) problems.Add("Hãy kết nối gian hàng (dùng file mẫu cho MVP)");
                if (!await db.Skus.AnyAsync(s => s.CompanyId == c.Id)) problems.Add("Hãy tải lên file dữ liệu hoặc dùng dữ liệu mẫu");
                if (problems.Count > 0) return Results.Problem(string.Join("; ", problems), statusCode: StatusCodes.Status400BadRequest);
                c.Onboarded = true;
                db.Log(c.Id, "Hoàn tất thiết lập tài khoản");
            }
            else if (req.Onboarded == false) c.Onboarded = false;
            await db.SaveChangesAsync();
            return Results.Ok(View(c));
        });
    }

    static Task<Company> LoadAsync(AppDbContext db, int id) =>
        db.Companies.Include(c => c.Industries).FirstAsync(c => c.Id == id);

    static object View(Company c) => new
    {
        c.Id, c.Name, c.Code, c.Scale, c.TaxCode, c.Connected, c.Onboarded, c.DataFile, c.DataUpdatedAt,
        industries = c.Industries.OrderBy(i => i.Code).Select(i => new { i.Code, i.Name, i.ShopCounts }),
        shopCount = Shops(c).Count,
    };

    public static List<object> Shops(Company c) =>
        c.Industries.OrderBy(i => i.Code)
            .SelectMany(ind => Platforms.All.SelectMany(p =>
                Enumerable.Range(1, ind.ShopCounts.GetValueOrDefault(p)).Select(i => (object)new
                {
                    code = $"{c.Code}-{ind.Code}-{p}-{i:000}",
                    platform = p,
                    industry = ind.Code,
                    industryName = ind.Name,
                    source = c.Connected ? "File mẫu (MVP)" : "Chưa kết nối",
                })))
            .ToList();

    static string NextIndustryCode(Company c)
    {
        for (var k = 0; ; k++)
        {
            var code = "NG" + (char)('A' + k);
            if (c.Industries.All(x => x.Code != code)) return code;
        }
    }

    static IResult? ValidateShops(Dictionary<string, int>? shops)
    {
        if (shops is null) return null;
        foreach (var (p, n) in Platforms.UpperKeys(shops)!)
        {
            if (!Platforms.IsValid(p)) return Results.Problem($"Sàn không hợp lệ: {p} (SHO/TTK/LAZ).", statusCode: StatusCodes.Status400BadRequest);
            if (n < 0 || n > MaxShopsPerPlatform) return Results.Problem($"Số shop mỗi sàn từ 0 đến {MaxShopsPerPlatform}.", statusCode: StatusCodes.Status400BadRequest);
        }
        return null;
    }

    static Dictionary<string, int> NormalizeShops(Dictionary<string, int>? s) =>
        Platforms.All.ToDictionary(p => p, p => Platforms.UpperKeys(s)?.GetValueOrDefault(p) ?? 0);
}
