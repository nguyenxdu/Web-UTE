using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;
using PlatformShock.Api.Services.Import;

namespace PlatformShock.Api.Endpoints;

/// <summary>
/// Giai đoạn 3 – Theo dõi & so sánh chính sách đa sàn:
/// B6 thu thập/trích xuất (AI đọc văn bản), B7 so sánh (TN1), lịch sử chính sách, kích hoạt khi hiệu lực.
/// </summary>
public static class PolicyEndpoints
{
    public static void MapPolicyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/policies").WithTags("Policies").RequireAuthorization();

        // Biểu phí hiện tại + sau thay đổi của 3 sàn
        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var pols = await db.PlatformPolicies.AsNoTracking().Where(p => p.CompanyId == u.CompanyId()).ToListAsync();
            return Results.Ok(Platforms.All.Select(p => pols.First(x => x.Platform == p)).Select(p => new
            {
                p.Platform, name = Platforms.Names[p.Platform], current = p.Current, next = p.Next, hasChange = p.Next is not null,
                p.Effective, p.Announced, p.Shipping, p.Returns, p.Promo, p.AdsInfo,
            }));
        });

        g.MapGet("/groups", () => PolicyGroups.All);

        // Thư viện chính sách (lọc theo sàn / trạng thái / nhóm)
        g.MapGet("/docs", async (string? platform, string? status, string? group, ClaimsPrincipal u, AppDbContext db) =>
        {
            var q = db.PolicyDocs.AsNoTracking().Where(d => d.CompanyId == u.CompanyId());
            if (!string.IsNullOrEmpty(platform)) q = q.Where(d => d.Platform == platform);
            if (!string.IsNullOrEmpty(status)) q = q.Where(d => d.Status == status);
            if (!string.IsNullOrEmpty(group)) q = q.Where(d => d.Group == group);
            return Results.Ok(await q.OrderBy(d => d.Id).ToListAsync());
        });

        // Lịch sử thay đổi chính sách (mới nhất trước)
        g.MapGet("/history", async (ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok((await db.PolicyDocs.AsNoTracking().Where(d => d.CompanyId == u.CompanyId()).ToListAsync())
                .OrderByDescending(d => d.Effective).ThenByDescending(d => d.Id)));

        // TN1: so sánh. VD /api/policies/compare?platforms=SHO,TTK,LAZ&groups=...&industry=NGB&price=200000
        g.MapGet("/compare", async (string? platforms, string? groups, string? industry, double? price, ClaimsPrincipal u, AppDbContext db) =>
        {
            var pf = await Portfolio.LoadAsync(db, u.CompanyId());
            var plats = Split(platforms).Where(Platforms.IsValid).Distinct().ToList();
            if (plats.Count == 0) plats = [.. Platforms.All];
            var grps = Split(groups, '|', ',').Where(PolicyGroups.All.Contains).ToList();
            if (grps.Count == 0) grps = [.. PolicyGroups.All.Take(3)];
            var ind = industry ?? pf.IndustryNames.Keys.OrderBy(k => k).FirstOrDefault() ?? "*";
            var p = price ?? 200_000;
            if (p <= 0) return Results.Problem("Giá bán mẫu phải > 0.", statusCode: 400);
            return Results.Ok(PolicyComparer.Compare(pf, plats, grps, ind, p));
        });

        // AI đọc hiểu văn bản (dán nội dung) → tham số có cấu trúc, CHƯA áp dụng.
        g.MapPost("/extract", async (PolicyExtractRequest req, ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok(await ExtractAsync(db, u.CompanyId(), req.Text)));

        // AI đọc hiểu file (.txt/.md/.docx)
        g.MapPost("/extract-file", async (IFormFile file, ClaimsPrincipal u, AppDbContext db) =>
        {
            if (file.Length is 0 or > DataEndpoints.MaxUploadBytes) return Results.Problem("File rỗng hoặc vượt quá 20MB.", statusCode: 400);
            string text;
            try
            {
                await using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                ms.Position = 0;
                text = DocumentText.Read(ms, file.FileName);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException)
            {
                return Results.Problem(ex.Message, statusCode: 400);
            }
            var cid = u.CompanyId();
            db.Log(cid, $"Tải lên văn bản chính sách: {file.FileName}");
            await db.SaveChangesAsync();
            return Results.Ok(new { fileName = file.FileName, text, extraction = await ExtractAsync(db, cid, text) });
        }).DisableAntiforgery();

        // Người dùng xác nhận/chỉnh sửa kết quả trích xuất → đưa vào hệ thống tính toán.
        g.MapPost("/", async (PolicyCreateRequest req, ClaimsPrincipal u, PolicyService svc) =>
        {
            var (doc, err) = await svc.ApplyAsync(u.CompanyId(), req);
            return err is not null ? Results.Problem(err, statusCode: 400) : Results.Created($"/api/policies/docs?platform={doc!.Platform}", doc);
        });

        // Cập nhật điều khoản văn bản (vận chuyển, trả hàng, KM, QC)
        g.MapPut("/{platform}/terms", async (string platform, PlatformTermsUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var pol = await db.PlatformPolicies.FirstOrDefaultAsync(p => p.CompanyId == u.CompanyId() && p.Platform == platform);
            if (pol is null) return Results.NotFound();
            pol.Shipping = req.Shipping ?? pol.Shipping;
            pol.Returns = req.Returns ?? pol.Returns;
            pol.Promo = req.Promo ?? pol.Promo;
            pol.AdsInfo = req.AdsInfo ?? pol.AdsInfo;
            db.Log(pol.CompanyId, $"Cập nhật điều khoản {Platforms.Names[platform]}");
            await db.SaveChangesAsync();
            return Results.Ok(pol);
        });

        // Kích hoạt thủ công biểu phí mới (khi đã tới ngày hiệu lực; job nền cũng tự làm mỗi giờ)
        g.MapPost("/{platform}/activate", async (string platform, ClaimsPrincipal u, PolicyService svc) =>
        {
            if (!Platforms.IsValid(platform)) return Results.NotFound();
            return await svc.ActivateAsync(u.CompanyId(), platform)
                ? Results.Ok(new { platform, activated = true })
                : Results.Problem("Sàn này không có biểu phí mới chờ hiệu lực.", statusCode: 400);
        });
    }

    static async Task<object> ExtractAsync(AppDbContext db, int companyId, string text)
    {
        var inds = await db.Industries.Where(i => i.CompanyId == companyId).ToDictionaryAsync(i => i.Code, i => i.Name);
        var x = PolicyExtractor.Extract(text, inds);
        var labels = new Dictionary<string, string>
        {
            ["platform"] = "sàn", ["feeType"] = "loại phí", ["newValue"] = "mức phí mới", ["oldValue"] = "mức phí cũ", ["effective"] = "ngày hiệu lực",
        };
        return new
        {
            extraction = x,
            warning = x.Missing.Count > 0
                ? $"Văn bản thiếu thông tin: {string.Join(", ", x.Missing.Select(m => labels[m]))}. Vui lòng xác nhận/bổ sung trước khi áp dụng."
                : "Đã trích xuất đủ thông tin. Vui lòng đối chiếu với văn bản gốc và xác nhận.",
            // Gợi ý body cho POST /api/policies sau khi người dùng xác nhận
            confirmRequest = new PolicyCreateRequest(x.Platform ?? "", x.FeeType ?? "", x.NewValue ?? 0, x.Effective, x.Industry, x.OldValue, x.Title),
        };
    }

    static IEnumerable<string> Split(string? s, params char[] seps) =>
        string.IsNullOrWhiteSpace(s) ? [] : s.Split(seps.Length == 0 ? [','] : seps, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
