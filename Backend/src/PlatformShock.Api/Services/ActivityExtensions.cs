using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services;

/// <summary>Ghi nhật ký thao tác (hiển thị ở "Lịch sử hoạt động"). Được lưu cùng SaveChanges của request.</summary>
public static class ActivityExtensions
{
    public static void Log(this AppDbContext db, int companyId, string text) =>
        db.Activities.Add(new ActivityLog { CompanyId = companyId, Text = text });

    /// <summary>Nhật ký quản trị (Trang 4 – Admin): người thực hiện, hoạt động, phân hệ, đối tượng, dữ liệu trước/sau, lý do.</summary>
    public static void AdminLog(this AppDbContext db, int? actorId, string actorName, string action, string module, string target,
        object? before = null, object? after = null, string? reason = null, string status = "success") =>
        db.AdminLogs.Add(new AdminLog
        {
            ActorId = actorId, ActorName = actorName, Action = action, Module = module, Target = target, Status = status, Reason = reason,
            Before = before is null ? null : before as string ?? System.Text.Json.JsonSerializer.Serialize(before),
            After = after is null ? null : after as string ?? System.Text.Json.JsonSerializer.Serialize(after),
        });
}
