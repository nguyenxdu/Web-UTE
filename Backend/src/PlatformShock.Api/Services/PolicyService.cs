using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;

namespace PlatformShock.Api.Services;

/// <summary>
/// Nghiệp vụ chính sách:
///  - Apply: đưa thay đổi phí (đã được người dùng XÁC NHẬN) vào biểu phí "Next" + lưu văn bản vào thư viện.
///  - Activate: khi tới ngày hiệu lực, Next → Current; văn bản cũ cùng loại chuyển "expired"
///    (vẫn giữ lại để phân tích lịch sử – Policy History).
/// ponytail: mỗi sàn chỉ có MỘT phiên bản chờ hiệu lực (Next) với ngày hiệu lực sớm nhất;
/// cần danh sách phiên bản theo ngày nếu một sàn công bố nhiều đợt thay đổi chồng nhau.
/// </summary>
public sealed class PolicyService(AppDbContext db, TimeProvider clock)
{
    DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<(PolicyDoc? Doc, string? Error)> ApplyAsync(int companyId, PolicyCreateRequest req)
    {
        if (!Platforms.IsValid(req.Platform)) return (null, "Sàn không hợp lệ (SHO/TTK/LAZ).");
        if (!FeeTypes.All.Contains(req.FeeType)) return (null, "Loại phí không hợp lệ (commission/payment/service/fixed).");
        if (req.FeeType != FeeTypes.Fixed && req.NewValue > 1) return (null, "Phí % nhập dạng tỉ lệ 0–1 (VD 0.13 = 13%).");
        if (req.Effective is null) return (null, "Thiếu ngày hiệu lực – cần xác nhận trước khi áp dụng.");

        var industries = await db.Industries.Where(i => i.CompanyId == companyId).ToDictionaryAsync(i => i.Code, i => i.Name);
        if (req.Industry is not null && req.FeeType != FeeTypes.Commission) return (null, "Chỉ phí hoa hồng mới áp dụng theo ngành.");
        if (req.Industry is not null && !industries.ContainsKey(req.Industry)) return (null, $"Ngành {req.Industry} chưa được khai báo.");

        var pol = await db.PlatformPolicies.FirstAsync(p => p.CompanyId == companyId && p.Platform == req.Platform);
        var next = (pol.Next ?? pol.Current).Clone();
        var cur = pol.Current;
        double old;
        switch (req.FeeType)
        {
            case FeeTypes.Commission when req.Industry is null:
                old = req.OldValue ?? cur.CommissionFor("*");
                foreach (var k in next.Commission.Keys.ToList()) next.Commission[k] = req.NewValue;
                next.Commission["*"] = req.NewValue;
                break;
            case FeeTypes.Commission:
                old = req.OldValue ?? cur.CommissionFor(req.Industry!);
                next.Commission[req.Industry!] = req.NewValue;
                break;
            case FeeTypes.Payment: old = req.OldValue ?? cur.Payment; next.Payment = req.NewValue; break;
            case FeeTypes.Service: old = req.OldValue ?? cur.Service; next.Service = req.NewValue; break;
            default: old = req.OldValue ?? cur.Fixed; next.Fixed = req.NewValue; break;
        }
        // Đã có phiên bản chờ → giữ ngày hiệu lực sớm nhất (cảnh báo sớm an toàn hơn)
        pol.Effective = pol.Next is not null && pol.Effective is { } e && e < req.Effective ? e : req.Effective;
        pol.Next = next;
        pol.Announced = Today;

        var change = req.FeeType == FeeTypes.Fixed
            ? $"{Fmt.Vnd(old)} → {Fmt.Vnd(req.NewValue)}/đơn"
            : $"{(req.Industry is null ? "" : industries[req.Industry] + " ")}{Fmt.Pct(old)} → {Fmt.Pct(req.NewValue)}";
        var baseCode = $"P-{req.Platform}-{req.Effective:yyMM}";
        var code = baseCode;
        for (var n = 2; await db.PolicyDocs.AnyAsync(d => d.CompanyId == companyId && d.Code == code); n++) code = $"{baseCode}-{n}";

        var doc = new PolicyDoc
        {
            CompanyId = companyId, Code = code, Platform = req.Platform,
            Title = string.IsNullOrWhiteSpace(req.Title) ? $"Điều chỉnh {FeeTypes.GroupOf(req.FeeType).ToLowerInvariant()}" : req.Title.Trim(),
            Group = FeeTypes.GroupOf(req.FeeType), Industries = req.Industry ?? "Tất cả", Change = change,
            Effective = req.Effective, Announced = Today, Status = PolicyStatus.Upcoming,
            FeeType = req.FeeType, Industry = req.Industry, OldValue = old, NewValue = req.NewValue, SourceText = req.SourceText,
            SourceUrl = Data.SeedData.OfficialSource(req.Platform),
        };
        db.PolicyDocs.Add(doc);
        db.Log(companyId, $"Cập nhật chính sách {Platforms.Names[req.Platform]}: {doc.Title} ({change})");
        await db.SaveChangesAsync();
        return (doc, null);
    }

    /// <summary>Biểu phí mới của một sàn chính thức có hiệu lực.</summary>
    public async Task<bool> ActivateAsync(int companyId, string platform)
    {
        var pol = await db.PlatformPolicies.FirstAsync(p => p.CompanyId == companyId && p.Platform == platform);
        if (pol.Next is null) return false;
        pol.Current = pol.Next;
        pol.Next = null;

        var docs = await db.PolicyDocs.Where(d => d.CompanyId == companyId && d.Platform == platform).ToListAsync();
        var activated = docs.Where(d => d.Status == PolicyStatus.Upcoming).ToList();
        foreach (var d in activated)
        {
            // Văn bản cũ cùng nhóm phí (và cùng ngành) bị thay thế → "expired"
            foreach (var old in docs.Where(o => o.Status == PolicyStatus.Active && o.Group == d.Group && (o.Industry == d.Industry || d.Industry is null)))
                old.Status = PolicyStatus.Expired;
            d.Status = PolicyStatus.Active;
        }
        db.Log(companyId, $"Biểu phí mới của {Platforms.Names[platform]} bắt đầu hiệu lực ({Fmt.Date(pol.Effective)})");
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Kích hoạt mọi biểu phí đã tới ngày hiệu lực (chạy định kỳ bởi PolicyActivationJob).</summary>
    public async Task<int> ActivateDueAsync()
    {
        var today = Today;
        var due = await db.PlatformPolicies.Where(p => p.Effective != null && p.Effective <= today)
            .Select(p => new { p.CompanyId, p.Platform, p.Next }).ToListAsync();
        var n = 0;
        foreach (var p in due.Where(x => x.Next is not null))
            if (await ActivateAsync(p.CompanyId, p.Platform)) n++;
        return n;
    }
}

/// <summary>Job nền: mỗi giờ kiểm tra và kích hoạt biểu phí đến hạn.</summary>
public sealed class PolicyActivationJob(IServiceScopeFactory scopes, ILogger<PolicyActivationJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var n = await scope.ServiceProvider.GetRequiredService<PolicyService>().ActivateDueAsync();
                if (n > 0) log.LogInformation("Đã kích hoạt {Count} biểu phí đến hạn", n);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Lỗi khi kích hoạt biểu phí đến hạn");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
