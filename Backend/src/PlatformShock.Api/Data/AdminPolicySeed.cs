using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using static PlatformShock.Api.Domain.Platforms;

namespace PlatformShock.Api.Data;

/// <summary>
/// Kho chính sách hệ thống mẫu (dữ liệu minh họa) – khớp các văn bản mặc định của doanh nghiệp,
/// kèm một bản nháp đang chờ Admin xác minh và vài yêu cầu hỗ trợ mẫu.
/// </summary>
public static class AdminPolicySeed
{
    static DateOnly D(int d, int m, int y) => new(y, m, d);

    /// <summary>Yêu cầu hỗ trợ mẫu của tài khoản demo.</summary>
    static async Task EnsureSupportAsync(AppDbContext db)
    {
        if (await db.SupportRequests.AnyAsync()) return;
        var demo = await db.Users.FirstOrDefaultAsync(u => u.Email == SeedData.DemoEmail);
        if (demo is null) return;
        SupportRequest S(string cat, string title, string content, int daysAgo) => new()
        {
            CompanyId = demo.CompanyId, UserId = demo.Id, Category = cat, Title = title, Content = content,
            CreatedAt = DateTime.UtcNow.AddDays(-daysAgo), UpdatedAt = DateTime.UtcNow.AddDays(-daysAgo),
        };
        db.SupportRequests.AddRange(
            S("policy", "Chưa thấy chính sách phí mới của Lazada", "Lazada vừa thông báo tăng phí ngành Thời trang nhưng thư viện chưa cập nhật.", 2),
            S("feature", "Đề xuất xuất báo cáo PDF hàng tháng", "Mong muốn có nút xuất báo cáo lợi nhuận theo tháng dạng PDF để gửi kế toán.", 5),
            S("calc", "Kết quả tính phí Voucher Xtra chưa đúng", "SKU giá 1.200.000đ đang tính voucher vượt mức tối đa?", 1));
        await db.SaveChangesAsync();
    }

    public static async Task EnsureAsync(AppDbContext db)
    {
        await EnsureSupportAsync(db);
        if (await db.AdminPolicies.AnyAsync()) return;
        AdminPolicy P(string code, string p, string group, string name, DateOnly eff, string status, string? feeType, string? cat, double? oldV, double? newV, string text, int version = 1) => new()
        {
            Code = code, Platform = p, Group = group, Name = name, Effective = eff, Announced = eff.AddDays(-25), Status = status, Version = version,
            FeeType = feeType, Category = cat, OldValue = oldV, NewValue = newV, Text = text, SourceUrl = SeedData.OfficialSource(p), CreatedBy = "System Admin",
            Confidence = 1, PublishedAt = status == AdminPolicyStatus.Published ? eff.AddDays(-20).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) : null,
            CreatedAt = eff.AddDays(-25).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), UpdatedAt = eff.AddDays(-20).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            FileName = $"{code}.txt", File = System.Text.Encoding.UTF8.GetBytes(text),
        };
        var v1 = P("CS-SHO-2607", Shopee, PolicyGroups.Commission, "Phí cố định ngành Mỹ phẩm", D(1, 7, 2026), AdminPolicyStatus.Published, FeeTypes.Commission, "Vẻ đẹp", 0.08, 0.10,
            "Shopee điều chỉnh phí cố định ngành Mỹ phẩm từ 8% lên 10%, áp dụng từ ngày 01/07/2026. Điều kiện áp dụng: shop thường.");
        var ttkOld = P("CS-TTK-2604", TikTok, PolicyGroups.Payment, "Phí xử lý giao dịch", D(1, 4, 2026), AdminPolicyStatus.Published, FeeTypes.Payment, null, 0.03, 0.04,
            "TikTok Shop điều chỉnh phí xử lý giao dịch từ 3% lên 4%, áp dụng từ ngày 01/04/2026.");
        db.AdminPolicies.AddRange(v1, ttkOld,
            P("CS-LAZ-2609", Lazada, PolicyGroups.Shipping, "Chương trình Freeship Max", D(1, 9, 2026), AdminPolicyStatus.Published, null, null, null, null,
                "Lazada điều chỉnh chương trình Freeship Max từ 5% lên 5,5%, tối đa 40.000đ/sản phẩm, áp dụng từ ngày 01/09/2026."),
            P("CS-SHO-2612", Shopee, PolicyGroups.Service, "Áp dụng phí hạ tầng 3.000đ/đơn", D(1, 12, 2026), AdminPolicyStatus.Published, FeeTypes.Fixed, null, 0, 3000,
                "Shopee áp dụng phí hạ tầng 3.000đ/đơn cho mọi đơn hàng thành công từ ngày 01/12/2026."));
        await db.SaveChangesAsync();

        var v2 = P("CS-SHO-2611", Shopee, PolicyGroups.Commission, "Điều chỉnh phí cố định ngành Mỹ phẩm & Thời trang", D(1, 12, 2026), AdminPolicyStatus.Published, FeeTypes.Commission, "Vẻ đẹp", 0.10, 0.13,
            "Shopee điều chỉnh phí cố định ngành Mỹ phẩm từ 10% lên 13%, Thời trang từ 10% lên 12%, áp dụng từ ngày 01/12/2026. Điều kiện áp dụng: shop thường và Mall.", 2);
        var t2 = P("CS-TTK-2611", TikTok, PolicyGroups.Payment, "Điều chỉnh phí xử lý giao dịch", D(15, 12, 2026), AdminPolicyStatus.Published, FeeTypes.Payment, null, 0.04, 0.05,
            "TikTok Shop điều chỉnh phí xử lý giao dịch từ 4% lên 5%, áp dụng từ ngày 15/12/2026.", 2);
        db.AdminPolicies.AddRange(v2, t2);
        // Bản nháp chờ xác minh: chưa có bản Lazada cùng nhóm để đối chiếu → "Chưa đủ dữ liệu"
        var draft = P("CS-LAZ-2702", Lazada, PolicyGroups.Commission, "Lazada điều chỉnh phí cố định ngành Thời trang", D(1, 2, 2027), AdminPolicyStatus.Draft, FeeTypes.Commission,
            "Thời trang, giày dép, túi xách", 0.09, 0.11, "Lazada thông báo tăng phí cố định ngành Thời trang từ 9% lên 11%, áp dụng từ ngày 01/02/2027.");
        draft.Confidence = 0.9; draft.UpdatedAt = DateTime.UtcNow.AddDays(-4); draft.CreatedAt = draft.UpdatedAt;
        db.AdminPolicies.Add(draft);
        await db.SaveChangesAsync();
        v2.PreviousId = v1.Id; t2.PreviousId = ttkOld.Id;

        var all = await db.AdminPolicies.ToListAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var p in all)
        {
            var prev = p.PreviousId is { } pid ? all.First(a => a.Id == pid) : AdminPolicyService.Baseline(all.Where(a => a.Effective < p.Effective).ToList(), p.Platform, p.Group, p.Category, p.Id, today);
            var (rows, insufficient) = AdminPolicyService.Analyze(p, prev);
            p.Analysis = JsonSerializer.Serialize(rows); p.InsufficientData = insufficient;
            p.AppliedCompanies = p.Status == AdminPolicyStatus.Published ? 1 : 0;
        }
        await db.SaveChangesAsync();
    }
}
