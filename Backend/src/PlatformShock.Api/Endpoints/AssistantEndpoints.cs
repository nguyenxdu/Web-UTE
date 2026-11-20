using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>Trợ lý AI (hỏi đáp) + Lịch sử hoạt động tài khoản.</summary>
public static class AssistantEndpoints
{
    public static void MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/assistant").WithTags("Assistant").RequireAuthorization();

        g.MapGet("/messages", async (ClaimsPrincipal u, AppDbContext db) => Results.Ok(new
        {
            suggestions = Assistant.Suggestions,
            messages = await db.ChatMessages.AsNoTracking().Where(m => m.CompanyId == u.CompanyId()).OrderBy(m => m.Id)
                .Select(m => new { m.FromUser, m.Text, m.CreatedAt }).ToListAsync(),
        }));

        g.MapPost("/ask", async (AskRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var cid = u.CompanyId();
            var answer = Assistant.Answer(await Portfolio.LoadAsync(db, cid), req.Question.Trim());
            db.ChatMessages.AddRange(
                new ChatMessage { CompanyId = cid, FromUser = true, Text = req.Question.Trim() },
                new ChatMessage { CompanyId = cid, FromUser = false, Text = answer });
            await db.SaveChangesAsync();
            return Results.Ok(new { question = req.Question.Trim(), answer });
        });

        g.MapDelete("/messages", async (ClaimsPrincipal u, AppDbContext db) =>
        {
            await db.ChatMessages.Where(m => m.CompanyId == u.CompanyId()).ExecuteDeleteAsync();
            return Results.NoContent();
        });

        // Hoạt động tài khoản (50 thao tác gần nhất)
        app.MapGet("/api/activity", async (ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok(await db.Activities.AsNoTracking().Where(a => a.CompanyId == u.CompanyId())
                .OrderByDescending(a => a.Id).Take(50).Select(a => new { a.Text, a.CreatedAt }).ToListAsync()))
            .WithTags("Activity").RequireAuthorization();
    }
}
