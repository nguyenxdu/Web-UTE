using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services;

/// <summary>Ghi nhật ký thao tác (hiển thị ở "Lịch sử hoạt động"). Được lưu cùng SaveChanges của request.</summary>
public static class ActivityExtensions
{
    public static void Log(this AppDbContext db, int companyId, string text) =>
        db.Activities.Add(new ActivityLog { CompanyId = companyId, Text = text });
}
