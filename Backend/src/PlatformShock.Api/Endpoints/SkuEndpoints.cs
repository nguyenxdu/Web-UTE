using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>Quản lý SKU – danh mục sản phẩm đã chuẩn hóa (CRUD, tìm kiếm, lọc ngành).</summary>
public static class SkuEndpoints
{
    public static void MapSkuEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/skus").WithTags("SKU").RequireAuthorization();

        g.MapGet("/", async (string? q, string? industry, ClaimsPrincipal u, AppDbContext db) =>
        {
            var list = await db.Skus.AsNoTracking().Where(s => s.CompanyId == u.CompanyId()).OrderBy(s => s.Id).ToListAsync();
            var term = q?.Trim().ToLowerInvariant();
            return Results.Ok(list
                .Where(s => string.IsNullOrEmpty(industry) || industry == "ALL" || s.Industry == industry)
                .Where(s => string.IsNullOrEmpty(term) || (s.Code + " " + s.Name).ToLowerInvariant().Contains(term))
                .Select(s => new
                {
                    s.Code, s.Name, s.Industry, s.Price, s.Cost, s.Pack, s.Ship, s.Ads, s.Voucher, s.Stock, s.Inbound,
                    s.ReturnRate, s.CancelRate, s.Sold,
                    lowStock = s.Stock < s.Sold.Values.Sum(),     // tồn kho < sản lượng 1 tháng
                    highReturn = s.ReturnRate > 0.07,
                }));
        });

        g.MapGet("/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
            await Find(db, u.CompanyId(), code) is { } s ? Results.Ok(s) : Results.NotFound());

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
            if (!req.Code.Equals(code, StringComparison.OrdinalIgnoreCase) && await Find(db, cid, req.Code) is not null)
                return Results.Problem($"SKU {req.Code} đã tồn tại.", statusCode: StatusCodes.Status409Conflict);
            Apply(s, req);
            db.Log(cid, $"Cập nhật SKU {s.Code}");
            await db.SaveChangesAsync();
            return Results.Ok(s);
        });

        g.MapDelete("/{code}", async (string code, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var s = await Find(db, cid, code);
            if (s is null) return Results.NotFound();
            db.Skus.Remove(s);
            db.Log(cid, $"Xóa SKU {s.Code}");
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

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
