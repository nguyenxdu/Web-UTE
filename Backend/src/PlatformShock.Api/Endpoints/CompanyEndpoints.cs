using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Thông tin doanh nghiệp, ngành hàng, gian hàng và dữ liệu theo gian hàng; trạng thái onboarding.
/// Onboarding: Thông tin công ty → Thông tin kinh doanh (sàn, shop, ngành) → Nhập dữ liệu gian hàng → Hoàn tất.
/// </summary>
public static class CompanyEndpoints
{
    public static void MapCompanyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/company").WithTags("Company").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db) => Results.Ok(View(await LoadAsync(db, u.CompanyId()))));

        g.MapGet("/options", () => Results.Ok(new { businessTypes = BusinessTypes.All, categories = Categories.Level1, platforms = Platforms.Names }));

        g.MapPut("/", async (CompanyUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            // Sau onboarding, thông tin doanh nghiệp bị khóa: phải nhập lại mật khẩu mới được sửa
            if (c.Onboarded)
            {
                var user = await db.Users.FirstAsync(x => x.Id == u.UserId());
                if (user.PasswordHash is not null && !AccountService.CheckPassword(user, req.Password ?? ""))
                    return Results.Problem("Vui lòng nhập lại đúng mật khẩu để chỉnh sửa thông tin doanh nghiệp.", statusCode: StatusCodes.Status403Forbidden);
            }
            if (req.BusinessType is not null && !BusinessTypes.All.Contains(req.BusinessType))
                return Results.Problem("Loại hình kinh doanh không hợp lệ.", statusCode: 400);
            if (c.Onboarded && string.IsNullOrWhiteSpace(req.BusinessType) && string.IsNullOrWhiteSpace(c.BusinessType))
                return Results.Problem("Vui lòng chọn loại hình kinh doanh.", statusCode: 400);
            c.Name = req.Name.Trim();
            c.Code = req.Code.ToUpperInvariant();
            if (req.BusinessType is not null) c.BusinessType = req.BusinessType;
            if (req.TaxCode is not null) c.TaxCode = req.TaxCode.Trim();
            if (req.Representative is not null) c.Representative = req.Representative.Trim();
            if (req.Phone is not null) c.Phone = req.Phone.Trim();
            if (req.ContactEmail is not null) c.ContactEmail = req.ContactEmail.Trim();
            db.Log(c.Id, "Cập nhật thông tin doanh nghiệp");
            await db.SaveChangesAsync();
            return Results.Ok(View(c));
        });

        // ---------------- Ngành hàng ----------------
        g.MapPost("/industries", async (IndustryRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var code = req.Code?.ToUpperInvariant() ?? ShopService.NextIndustryCode(c);
            if (c.Industries.Any(x => x.Code == code))
                return Results.Problem($"Mã ngành {code} đã tồn tại.", statusCode: StatusCodes.Status409Conflict);
            var ind = new Industry { Code = code, Name = req.Name.Trim(), Category = req.Category ?? Categories.Guess(req.Name) };
            c.Industries.Add(ind);
            db.Log(c.Id, $"Thêm ngành hàng {code} – {ind.Name}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/company/industries/{code}", new { ind.Code, ind.Name, ind.Category });
        });

        g.MapPut("/industries/{code}", async (string code, IndustryRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var ind = c.Industries.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (ind is null) return Results.NotFound();
            ind.Name = req.Name.Trim();
            if (req.Category is not null) ind.Category = req.Category;
            db.Log(c.Id, $"Cập nhật ngành hàng {ind.Code}");
            await db.SaveChangesAsync();
            return Results.Ok(new { ind.Code, ind.Name, ind.Category });
        });

        g.MapDelete("/industries/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var ind = c.Industries.FirstOrDefault(x => x.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
            if (ind is null) return Results.NotFound();
            if (c.Industries.Count <= 1) return Results.Problem("Cần ít nhất một ngành hàng.", statusCode: StatusCodes.Status400BadRequest);
            if (c.Shops.Any(s => s.Industries.Contains(ind.Code)) || await db.Skus.AnyAsync(s => s.CompanyId == c.Id && s.Industry == ind.Code))
                return Results.Problem("Ngành hàng đang được shop hoặc SKU sử dụng.", statusCode: StatusCodes.Status409Conflict);
            db.Industries.Remove(ind);
            db.Log(c.Id, $"Xóa ngành hàng {ind.Code} – {ind.Name}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---------------- Gian hàng ----------------
        g.MapGet("/shops", async (ClaimsPrincipal u, AppDbContext db) => Results.Ok(ShopsView(await LoadAsync(db, u.CompanyId()))));

        // Bước "Thông tin kinh doanh": gửi toàn bộ danh sách shop (có Id = sửa, không Id = thêm, thiếu = xóa)
        g.MapPut("/shops", async (ShopsReplaceRequest req, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            if (req.Shops.Count == 0) return Results.Problem("Chọn ít nhất một sàn và khai báo ít nhất một shop.", statusCode: 400);
            foreach (var s in req.Shops)
                if (ShopService.Validate(s) is { } err) return Results.Problem(err, statusCode: 400);
            if (req.Shops.GroupBy(s => s.Platform.ToUpperInvariant()).Any(gr => gr.Count() > ShopService.MaxShopsPerPlatform))
                return Results.Problem($"Tối đa {ShopService.MaxShopsPerPlatform} shop mỗi sàn.", statusCode: 400);

            // Shop giữ lại = có Id và cùng sàn; đổi sàn coi như xóa shop cũ, thêm shop mới
            var keep = req.Shops.Where(s => s.Id is not null && c.Shops.Any(x => x.Id == s.Id && x.Platform == s.Platform.ToUpperInvariant()))
                .Select(s => s.Id!.Value).ToHashSet();
            foreach (var old in c.Shops.Where(s => !keep.Contains(s.Id)).ToList()) await svc.RemoveAsync(c, old);
            foreach (var s in req.Shops)
            {
                var shop = s.Id is { } id && keep.Contains(id) ? c.Shops.First(x => x.Id == id) : null;
                if (shop is not null) svc.Update(c, shop, s);
                else svc.Add(c, s);
            }
            db.Log(c.Id, $"Khai báo {req.Shops.Count} gian hàng trên {req.Shops.Select(s => s.Platform.ToUpperInvariant()).Distinct().Count()} sàn");
            await db.SaveChangesAsync();
            return Results.Ok(ShopsView(c));
        });

        g.MapPost("/shops", async (ShopInput req, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            if (ShopService.Validate(req) is { } err) return Results.Problem(err, statusCode: 400);
            if (string.IsNullOrWhiteSpace(req.Name)) return Results.Problem("Vui lòng nhập tên gian hàng.", statusCode: 400);
            if (c.Shops.Count(s => s.Platform == req.Platform.ToUpperInvariant()) >= ShopService.MaxShopsPerPlatform)
                return Results.Problem($"Tối đa {ShopService.MaxShopsPerPlatform} shop mỗi sàn.", statusCode: 400);
            var shop = svc.Add(c, req);
            await db.SaveChangesAsync();
            db.Log(c.Id, $"Thêm gian hàng {shop.CodeFor(c.Code)} – {shop.Name}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/company/shops/{shop.Id}", ShopService.View(shop, c.Code, Names(c)));
        });

        g.MapPut("/shops/{id:int}", async (int id, ShopInput req, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var shop = c.Shops.FirstOrDefault(s => s.Id == id);
            if (shop is null) return Results.NotFound();
            if (req.Type is not null && !ShopTypes.IsValid(req.Type)) return Results.Problem("Loại shop là 'mall' hoặc 'normal'.", statusCode: 400);
            if (req.Industries is { Count: 0 }) return Results.Problem("Mỗi shop cần chọn ít nhất một ngành hàng.", statusCode: 400);
            svc.Update(c, shop, req);
            db.Log(c.Id, $"Cập nhật gian hàng {shop.CodeFor(c.Code)}");
            await db.SaveChangesAsync();
            return Results.Ok(ShopService.View(shop, c.Code, Names(c)));
        });

        g.MapDelete("/shops/{id:int}", async (int id, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var shop = c.Shops.FirstOrDefault(s => s.Id == id);
            if (shop is null) return Results.NotFound();
            var code = shop.CodeFor(c.Code);
            await svc.RemoveAsync(c, shop);
            db.Log(c.Id, $"Xóa gian hàng {code}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---------------- File dữ liệu từng shop: tải lên / xem / tải xuống / cập nhật / xóa ----------------
        g.MapPost("/shops/{id:int}/file", async (int id, IFormFile file, bool? dryRun, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var shop = c.Shops.FirstOrDefault(s => s.Id == id);
            if (shop is null) return Results.NotFound();
            if (file.Length == 0) return Results.Problem("File rỗng.", statusCode: 400);
            if (file.Length > DataEndpoints.MaxUploadBytes) return Results.Problem("File vượt quá 20MB.", statusCode: 413);
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            ShopService.ShopImport r;
            try { r = await svc.ImportShopFileAsync(c, shop, file.FileName, ms.ToArray(), dryRun == true); }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException or System.IO.InvalidDataException)
            {
                return Results.Problem(ex.Message, statusCode: 400);
            }
            if (r.Result.MissingRequired.Count > 0 || r.Result.Skus.Count == 0)
                return Results.UnprocessableEntity(new
                {
                    message = "Dữ liệu chưa đủ để phân tích.",
                    r.Result.MissingRequired, r.Result.Warnings, r.Result.Mapping, r.Result.RowsRead,
                });
            if (dryRun != true)
            {
                db.Log(c.Id, $"Tải dữ liệu gian hàng {shop.CodeFor(c.Code)}: {shop.DataFileName} ({r.Saved} SKU)");
                await db.SaveChangesAsync();
            }
            return Results.Ok(new
            {
                shop = ShopService.View(shop, c.Code, Names(c)),
                fileName = file.FileName, rowsRead = r.Result.RowsRead, skus = r.Result.Skus.Count, saved = dryRun != true,
                mapping = r.Result.Mapping, warnings = r.Result.Warnings,
            });
        }).DisableAntiforgery();

        g.MapGet("/shops/{id:int}/file", async (int id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var shop = await db.Shops.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == u.CompanyId());
            if (shop?.DataFile is null) return Results.NotFound();
            var type = shop.DataFileName!.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" : "text/csv; charset=utf-8";
            return Results.File(shop.DataFile, type, shop.DataFileName);
        });

        // Xem dữ liệu đã chuẩn hóa của shop
        g.MapGet("/shops/{id:int}/data", async (int id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var shop = await db.Shops.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == cid);
            if (shop is null) return Results.NotFound();
            var rows = await db.ShopSkus.AsNoTracking().Where(x => x.ShopId == id).OrderBy(x => x.SkuCode).ToListAsync();
            var codes = rows.Select(r => r.SkuCode).ToList();
            var names = await db.Skus.AsNoTracking().Where(s => s.CompanyId == cid && codes.Contains(s.Code)).ToDictionaryAsync(s => s.Code, s => s.Name);
            return Results.Ok(new
            {
                shop.Id, fileName = shop.DataFileName, shop.DataUpdatedAt,
                rows = rows.Select(r => new { sku = r.SkuCode, name = names.GetValueOrDefault(r.SkuCode, r.SkuCode), r.PlatformSku, r.Price, r.Stock, r.Sold }),
            });
        });

        g.MapDelete("/shops/{id:int}/file", async (int id, ClaimsPrincipal u, AppDbContext db, ShopService svc) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            var shop = c.Shops.FirstOrDefault(s => s.Id == id);
            if (shop is null) return Results.NotFound();
            if (shop.DataFileName is null && shop.DataSkus == 0) return Results.NotFound();
            await svc.ClearShopDataAsync(c.Id, shop);
            db.Log(c.Id, $"Xóa file dữ liệu gian hàng {shop.CodeFor(c.Code)}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        // ---------------- Onboarding ----------------
        g.MapPut("/onboarding", async (OnboardingUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await LoadAsync(db, u.CompanyId());
            if (req.Connected is { } conn) c.Connected = conn;
            if (req.Onboarded == true)
            {
                var problems = new List<string>();
                if (string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Code) || string.IsNullOrWhiteSpace(c.BusinessType))
                    problems.Add("Vui lòng nhập đủ thông tin công ty (tên, mã, loại hình kinh doanh)");
                if (c.Shops.Count == 0) problems.Add("Hãy khai báo ít nhất một gian hàng");
                if (!await db.Skus.AnyAsync(s => s.CompanyId == c.Id)) problems.Add("Hãy tải lên dữ liệu gian hàng hoặc dùng dữ liệu mẫu");
                if (problems.Count > 0) return Results.Problem(string.Join("; ", problems), statusCode: StatusCodes.Status400BadRequest);
                c.Onboarded = true;
                c.Connected = true;
                db.Log(c.Id, "Hoàn tất thiết lập tài khoản");
            }
            else if (req.Onboarded == false) c.Onboarded = false;
            await db.SaveChangesAsync();
            return Results.Ok(View(c));
        });
    }

    public static Task<Company> LoadAsync(AppDbContext db, int id) =>
        db.Companies.Include(c => c.Industries).Include(c => c.Shops).FirstAsync(c => c.Id == id);

    static Dictionary<string, string> Names(Company c) => c.Industries.ToDictionary(i => i.Code, i => i.Name);

    static object View(Company c) => new
    {
        c.Id, c.Name, c.Code, c.BusinessType, c.TaxCode, c.Representative, c.Phone, c.ContactEmail,
        c.Connected, c.Onboarded, c.DataFile, c.DataUpdatedAt, c.Plan, c.PlanExpires, c.Status,
        industries = c.Industries.OrderBy(i => i.Code).Select(i => new { i.Code, i.Name, i.Category }),
        shops = ShopsView(c),
        shopCount = c.Shops.Count,
    };

    public static List<object> ShopsView(Company c)
    {
        var names = Names(c);
        return c.Shops.OrderBy(s => Array.IndexOf(Platforms.All, s.Platform)).ThenBy(s => s.Seq)
            .Select(s => ShopService.View(s, c.Code, names)).ToList();
    }
}
