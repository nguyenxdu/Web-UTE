using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>B8 – Cảnh báo thay đổi chính sách & cảnh báo lợi nhuận (Profit Alert).</summary>
public static class AlertEndpoints
{
    public static void MapAlertEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/alerts").WithTags("Alerts").RequireAuthorization();

        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var (list, _) = await LoadAsync(db, u.CompanyId());
            return Results.Ok(new { unread = list.Count(a => !a.Read), items = list });
        });

        g.MapGet("/unread-count", async (ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok(new { unread = (await LoadAsync(db, u.CompanyId())).Alerts.Count(a => !a.Read) }));

        g.MapPost("/{id}/read", async (string id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var (list, read) = await LoadAsync(db, cid);
            if (list.All(a => a.Id != id)) return Results.NotFound();
            if (!read.Contains(id)) { db.AlertReads.Add(new AlertRead { CompanyId = cid, AlertId = id }); await db.SaveChangesAsync(); }
            return Results.NoContent();
        });

        g.MapPost("/read-all", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var (list, read) = await LoadAsync(db, cid);
            db.AlertReads.AddRange(list.Where(a => !read.Contains(a.Id)).Select(a => new AlertRead { CompanyId = cid, AlertId = a.Id }));
            await db.SaveChangesAsync();
            return Results.NoContent();
        });
    }

    static async Task<(List<Alert> Alerts, HashSet<string> Read)> LoadAsync(AppDbContext db, int cid)
    {
        var pf = await Portfolio.LoadAsync(db, cid);
        var read = (await db.AlertReads.Where(r => r.CompanyId == cid).Select(r => r.AlertId).ToListAsync()).ToHashSet();
        return (AlertBuilder.Build(pf).Select(a => a with { Read = read.Contains(a.Id) }).ToList(), read);
    }
}
