using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services.Analysis;

namespace PlatformShock.Api.Services;

/// <summary>Một dòng bảng "Kết quả AI phân tích": nội dung | chính sách hiện tại | chính sách mới | kết quả.</summary>
public sealed record AnalysisRow(string Item, string Current, string New, string Result);

/// <summary>
/// Quy trình Admin: Tải lên → AI đọc & trích xuất → đối chiếu với phiên bản ĐANG HIỆN HÀNH cùng sàn + cùng nhóm
/// → hiển thị (Mới / Tăng / Giảm / Thay đổi / Không đổi / Chưa xác định) → Admin chỉnh sửa, xác minh → công bố.
/// AI chỉ hỗ trợ; chưa có bản cũ để đối chiếu → "Chưa đủ dữ liệu" thay vì tự kết luận.
/// </summary>
public sealed class AdminPolicyService(AppDbContext db, PolicyService policies, TimeProvider clock)
{
    public const string NotEnough = "Chưa đủ dữ liệu";
    DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    /// <summary>Trạng thái hiển thị: pending / rejected / upcoming (sắp có hiệu lực) / active (đang hiện hành) / expired (hết hiệu lực).</summary>
    public static string DisplayStatus(AdminPolicy p, IReadOnlyCollection<AdminPolicy> all, DateOnly today)
    {
        if (p.Status == AdminPolicyStatus.Draft) return "pending";
        if (p.Status == AdminPolicyStatus.Rejected) return "rejected";
        if (p.Status == AdminPolicyStatus.Stopped) return "expired";
        if (p.Effective is { } e && e > today) return "upcoming";
        // Bị thay thế bởi phiên bản mới hơn cùng sàn + nhóm (cùng danh mục) đã có hiệu lực
        var superseded = all.Any(o => o.Id != p.Id && o.Status == AdminPolicyStatus.Published && o.Platform == p.Platform && o.Group == p.Group
                                      && o.Category == p.Category && o.Effective is { } oe && oe <= today && oe > (p.Effective ?? DateOnly.MinValue));
        return superseded ? "expired" : "active";
    }

    /// <summary>Phiên bản đang hiện hành (hoặc mới nhất đã công bố) cùng sàn + nhóm + danh mục để đối chiếu.</summary>
    public static AdminPolicy? Baseline(IReadOnlyCollection<AdminPolicy> all, string platform, string group, string? category, int? excludeId, DateOnly today) =>
        all.Where(o => o.Id != excludeId && o.Status == AdminPolicyStatus.Published && o.Platform == platform && o.Group == group && o.Category == category)
            .OrderByDescending(o => DisplayStatus(o, all, today) == "active").ThenByDescending(o => o.Effective).FirstOrDefault();

    static string Val(string? feeType, double? v) => v is null ? "—" : feeType == FeeTypes.Fixed ? Fmt.Vnd(v.Value) + "/đơn" : Fmt.Pct(v.Value);

    static string? Condition(string text)
    {
        var m = Regex.Match(text, @"[^.\n]*(điều kiện|áp dụng cho)[^.\n]*", RegexOptions.IgnoreCase);
        return m.Success ? m.Value.Trim() : null;
    }

    /// <summary>Bảng đối chiếu AI giữa bản mới và bản hiện hành.</summary>
    public static (List<AnalysisRow> Rows, bool Insufficient) Analyze(AdminPolicy p, AdminPolicy? prev)
    {
        if (prev is null)
            return ([
                new("Mức phí", "—", Val(p.FeeType, p.NewValue), NotEnough),
                new("Phạm vi ngành hàng", "—", p.Category ?? "Tất cả ngành", NotEnough),
                new("Ngày hiệu lực", "—", Fmt.Date(p.Effective), NotEnough),
                new("Điều kiện áp dụng", "—", Condition(p.Text) ?? "Chưa xác định", NotEnough),
            ], true);
        string Fee()
        {
            if (p.NewValue is null) return "Chưa xác định";
            if (prev.NewValue is null) return "Mới";
            var d = p.NewValue.Value - prev.NewValue.Value;
            return Math.Abs(d) < 1e-9 ? "Không đổi" : d > 0 ? "Tăng" : "Giảm";
        }
        var c0 = Condition(prev.Text); var c1 = Condition(p.Text);
        return ([
            new("Mức phí", Val(prev.FeeType, prev.NewValue), Val(p.FeeType, p.NewValue), Fee()),
            new("Phạm vi ngành hàng", prev.Category ?? "Tất cả ngành", p.Category ?? "Tất cả ngành", prev.Category == p.Category ? "Không đổi" : "Thay đổi"),
            new("Ngày hiệu lực", Fmt.Date(prev.Effective), Fmt.Date(p.Effective), prev.Effective == p.Effective ? "Không đổi" : "Thay đổi"),
            new("Điều kiện áp dụng", c0 ?? "—", c1 ?? "Chưa xác định",
                c1 is null ? "Chưa xác định" : c0 is null ? "Mới" : string.Equals(c0, c1, StringComparison.OrdinalIgnoreCase) ? "Không đổi" : "Thay đổi"),
        ], false);
    }

    /// <summary>AI đọc văn bản: loại phí, mức cũ/mới, ngày hiệu lực, danh mục; điền vào bản ghi (không ghi đè giá trị Admin đã nhập).</summary>
    public static void Extract(AdminPolicy p)
    {
        if (string.IsNullOrWhiteSpace(p.Text)) { p.Confidence = 0; return; }
        var x = PolicyExtractor.Extract(p.Text);
        p.FeeType ??= x.FeeType;
        p.NewValue ??= x.NewValue;
        p.OldValue ??= x.OldValue;
        p.Effective ??= x.Effective;
        if (string.IsNullOrEmpty(p.Group) && x.FeeType is not null) p.Group = FeeTypes.GroupOf(x.FeeType);
        if (p.Category is null && Regex.Match(p.Text, @"ngành\s+([\p{L} &,]+?)(\s+(từ|lên|tăng|giảm|là)|[,.])", RegexOptions.IgnoreCase) is { Success: true } m)
        {
            var cat = Categories.Guess(m.Groups[1].Value);
            if (cat != "Các hạng mục khác") p.Category = cat;
        }
        p.Confidence = x.Confidence;
    }

    public async Task<List<AdminPolicy>> AllAsync() => await db.AdminPolicies.ToListAsync();

    /// <summary>Chạy lại AI trích xuất + đối chiếu cho bản nháp.</summary>
    public async Task ReanalyzeAsync(AdminPolicy p)
    {
        var all = await db.AdminPolicies.AsNoTracking().ToListAsync();
        var prev = p.PreviousId is { } pid ? all.FirstOrDefault(o => o.Id == pid && o.Status == AdminPolicyStatus.Published) : null;
        prev ??= Baseline(all, p.Platform, p.Group, p.Category, p.Id, Today);
        var (rows, insufficient) = Analyze(p, prev);
        p.Analysis = JsonSerializer.Serialize(rows);
        p.InsufficientData = insufficient;
    }

    /// <summary>
    /// Công bố: cập nhật biểu phí + thư viện chính sách của MỌI doanh nghiệp. Thay đổi phí tính được (loại phí + mức mới)
    /// đi qua PolicyService.ApplyAsync; văn bản thông tin (vận chuyển, điều kiện…) được thêm vào thư viện.
    /// Phí theo danh mục áp vào các ngành của doanh nghiệp thuộc danh mục đó.
    /// </summary>
    public async Task<int> PublishAsync(AdminPolicy p)
    {
        var companies = await db.Companies.Include(c => c.Industries).Where(c => !c.IsSystem).ToListAsync();
        var applied = 0;
        foreach (var c in companies)
        {
            var any = false;
            if (p.FeeType is not null && p.NewValue is not null && p.Effective is not null)
            {
                var targets = p.FeeType == FeeTypes.Commission && p.Category is not null
                    ? c.Industries.Where(i => i.Category == p.Category).Select(i => (string?)i.Code).ToList()
                    : [null];
                foreach (var ind in targets)
                {
                    var (doc, err) = await policies.ApplyAsync(c.Id, new PolicyCreateRequest(p.Platform, p.FeeType, p.NewValue.Value, p.Effective, ind, p.OldValue, p.Name, p.Text));
                    if (doc is null) continue;
                    doc.AdminPolicyId = p.Id; doc.SourceUrl = p.SourceUrl ?? doc.SourceUrl; doc.Announced = p.Announced ?? doc.Announced;
                    any = true;
                }
            }
            if (!any)
            {
                var code = $"ADM-{p.Code}";
                if (!await db.PolicyDocs.AnyAsync(d => d.CompanyId == c.Id && d.Code == code))
                    db.PolicyDocs.Add(new PolicyDoc
                    {
                        CompanyId = c.Id, Code = code, Platform = p.Platform, Title = p.Name, Group = p.Group, Industries = p.Category ?? "Tất cả",
                        Change = p.NewValue is null ? "Xem văn bản chính sách" : Val(p.FeeType, p.OldValue) + " → " + Val(p.FeeType, p.NewValue),
                        Effective = p.Effective, Announced = p.Announced ?? Today,
                        Status = p.Effective is { } e && e > Today ? PolicyStatus.Upcoming : PolicyStatus.Active,
                        SourceText = p.Text, SourceUrl = p.SourceUrl, AdminPolicyId = p.Id,
                    });
                db.Log(c.Id, $"PLATFORM-SHOCK AI cập nhật chính sách {Platforms.Names[p.Platform]}: {p.Name}");
            }
            applied++;
        }
        p.Status = AdminPolicyStatus.Published;
        p.PublishedAt = DateTime.UtcNow;
        p.UpdatedAt = DateTime.UtcNow;
        p.AppliedCompanies = applied;
        await db.SaveChangesAsync();
        return applied;
    }

    /// <summary>Ngừng áp dụng: văn bản liên quan trong thư viện doanh nghiệp chuyển "đã thay thế".</summary>
    public async Task StopAsync(AdminPolicy p)
    {
        p.Status = AdminPolicyStatus.Stopped; p.UpdatedAt = DateTime.UtcNow;
        foreach (var d in await db.PolicyDocs.Where(d => d.AdminPolicyId == p.Id).ToListAsync()) d.Status = PolicyStatus.Expired;
        await db.SaveChangesAsync();
    }

    public static string NextCode(IReadOnlyCollection<AdminPolicy> all, string platform, DateOnly? effective)
    {
        var baseCode = $"CS-{platform}-{(effective ?? DateOnly.FromDateTime(DateTime.Today)):yyMM}";
        var code = baseCode;
        for (var n = 2; all.Any(a => a.Code == code); n++) code = $"{baseCode}-{n}";
        return code;
    }
}
