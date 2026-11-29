using System.Security.Claims;
using System.Text.Json;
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
/// Role System Admin – 4 trang: Dashboard Admin, Quản lý chính sách, Quản lý người dùng & doanh nghiệp, Nhật ký hoạt động.
/// Admin quản trị nền tảng; KHÔNG truy cập dữ liệu kinh doanh, gian hàng, SKU của doanh nghiệp (không có endpoint nào trả về).
/// </summary>
public static class AdminEndpoints
{
    public static readonly Dictionary<string, string> SupportCategories = new()
    {
        ["account"] = "Tài khoản", ["data"] = "Dữ liệu", ["calc"] = "Tính toán", ["policy"] = "Chính sách", ["feature"] = "Tính năng",
    };
    static readonly string[] OpenSupport = ["new", "processing", "forwarded"];

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization("admin");

        // ======================= Trang 1 – Dashboard =======================
        g.MapGet("/dashboard", async (AppDbContext db, TimeProvider clock) =>
        {
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var all = await db.AdminPolicies.AsNoTracking().ToListAsync();
            var st = all.ToDictionary(p => p.Id, p => AdminPolicyService.DisplayStatus(p, all, today));
            var companies = await db.Companies.AsNoTracking().CountAsync(c => !c.IsSystem);
            var support = await db.SupportRequests.AsNoTracking().ToListAsync();
            var logs = await db.AdminLogs.AsNoTracking().OrderByDescending(l => l.CreatedAt).Take(6).ToListAsync();

            // Cảnh báo dữ liệu: chưa xác minh, thiếu thông tin, có vấn đề
            var alerts = new List<object>();
            foreach (var p in all.Where(p => p.Status == AdminPolicyStatus.Draft))
            {
                var days = (DateTime.UtcNow - p.CreatedAt).Days;
                alerts.Add(new { level = days >= 3 ? "bad" : "warn", policyId = p.Id, text = $"{p.Name} ({Platforms.Names[p.Platform]}) chưa được xác minh{(days > 0 ? $" – chờ {days} ngày" : "")}." });
                if (p.InsufficientData) alerts.Add(new { level = "warn", policyId = p.Id, text = $"{p.Name}: chưa có chính sách cũ cùng sàn & nhóm để đối chiếu (chưa đủ dữ liệu)." });
            }
            foreach (var p in all.Where(p => p.Status is AdminPolicyStatus.Published or AdminPolicyStatus.Draft))
            {
                if (string.IsNullOrWhiteSpace(p.SourceUrl)) alerts.Add(new { level = "warn", policyId = p.Id, text = $"{p.Name}: thiếu nguồn tài liệu chính thức." });
                if (p.Effective is null) alerts.Add(new { level = "bad", policyId = p.Id, text = $"{p.Name}: thiếu ngày hiệu lực." });
                if (p.Group is PolicyGroups.Commission or PolicyGroups.Payment or PolicyGroups.Service && p.NewValue is null)
                    alerts.Add(new { level = "warn", policyId = p.Id, text = $"{p.Name}: chưa xác định mức phí." });
            }
            var catUpcoming = await db.CategoryFees.AsNoTracking().CountAsync(f => f.Status == "upcoming");
            if (catUpcoming > 0) alerts.Add(new { level = "info", policyId = (int?)null, text = $"{catUpcoming} mức phí theo danh mục đã công bố, chưa hiệu lực – kiểm tra khi tới ngày áp dụng." });

            object Brief(AdminPolicy p) => new { p.Id, p.Code, p.Name, p.Platform, p.Group, p.Effective, p.PublishedAt, status = st[p.Id] };
            return Results.Ok(new
            {
                kpi = new
                {
                    platforms = Platforms.All.Length,
                    policies = all.Count(p => p.Status != AdminPolicyStatus.Rejected),
                    needUpdate = all.Count(p => p.Status == AdminPolicyStatus.Draft),
                    upcoming = st.Values.Count(s => s == "upcoming"),
                    companies,
                    supportOpen = support.Count(s => OpenSupport.Contains(s.Status)),
                },
                recentlyPublished = all.Where(p => p.Status == AdminPolicyStatus.Published).OrderByDescending(p => p.PublishedAt).Take(5).Select(Brief),
                upcoming = all.Where(p => st[p.Id] == "upcoming").OrderBy(p => p.Effective).Select(p => new
                {
                    p.Id, p.Code, p.Name, p.Platform, p.Effective, daysLeft = p.Effective!.Value.DayNumber - today.DayNumber,
                }),
                recentActivity = logs,
                featureRequests = support.Where(s => s.Category == "feature" && OpenSupport.Contains(s.Status)).OrderByDescending(s => s.CreatedAt)
                    .Select(s => new { s.Id, s.Title, s.Status, s.CreatedAt }),
                dataAlerts = alerts,
            });
        });

        // ======================= Trang 2 – Quản lý chính sách =======================
        g.MapGet("/policies", async (string? platform, string? group, string? status, DateOnly? from, DateOnly? to, string? q, AppDbContext db, TimeProvider clock) =>
        {
            var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
            var all = await db.AdminPolicies.AsNoTracking().ToListAsync();
            var term = q?.Trim().ToLowerInvariant();
            var list = all.Select(p => (p, s: AdminPolicyService.DisplayStatus(p, all, today)))
                .Where(x => !Platforms.IsValid(platform) || x.p.Platform == platform)
                .Where(x => string.IsNullOrEmpty(group) || x.p.Group == group)
                .Where(x => string.IsNullOrEmpty(status) || x.s == status)
                .Where(x => from is null || DateOnly.FromDateTime(x.p.UpdatedAt) >= from)
                .Where(x => to is null || DateOnly.FromDateTime(x.p.UpdatedAt) <= to)
                .Where(x => string.IsNullOrEmpty(term) || (x.p.Code + " " + x.p.Name).ToLowerInvariant().Contains(term))
                .OrderBy(x => x.s == "pending" ? 0 : 1).ThenByDescending(x => x.p.UpdatedAt)
                .Select(x => new
                {
                    x.p.Id, x.p.Code, x.p.Name, x.p.Platform, x.p.Group, x.p.Category, x.p.Effective, x.p.Announced, x.p.Version, status = x.s,
                    x.p.UpdatedAt, x.p.PublishedAt, hasFile = x.p.FileName != null, x.p.SourceUrl, x.p.InsufficientData,
                });
            return Results.Ok(new { items = list, groups = PolicyGroups.All, categories = Categories.Level1 });
        });

        g.MapGet("/policies/{id:int}", async (int id, AppDbContext db, TimeProvider clock) =>
        {
            var all = await db.AdminPolicies.AsNoTracking().ToListAsync();
            var p = all.FirstOrDefault(x => x.Id == id);
            return p is null ? Results.NotFound() : Results.Ok(await Detail(db, p, all, DateOnly.FromDateTime(clock.GetLocalNow().DateTime)));
        });

        g.MapGet("/policies/{id:int}/file", async (int id, AppDbContext db) =>
        {
            var p = await db.AdminPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (p?.File is null) return Results.NotFound();
            var ext = Path.GetExtension(p.FileName!).ToLowerInvariant();
            var type = ext switch
            {
                ".pdf" => "application/pdf",
                ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                _ => "text/plain; charset=utf-8",
            };
            return Results.File(p.File, type, p.FileName);
        });

        // + Tải lên chính sách mới (multipart): sàn, nhóm, tên, file, ngày công bố, ngày hiệu lực, nguồn, nội dung (tùy chọn)
        g.MapPost("/policies", async (HttpRequest http, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc) =>
            await Upload(http, u, db, svc, null)).DisableAntiforgery();

        // Cập nhật phiên bản mới của một chính sách → bản nháp mới, đối chiếu với phiên bản cũ
        g.MapPost("/policies/{id:int}/version", async (int id, HttpRequest http, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc) =>
        {
            var prev = await db.AdminPolicies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            return prev is null ? Results.NotFound() : await Upload(http, u, db, svc, prev);
        }).DisableAntiforgery();

        // Admin chỉnh sửa thông tin chưa chính xác / bảng đối chiếu (chỉ bản nháp)
        g.MapPut("/policies/{id:int}", async (int id, AdminPolicyEdit req, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc) =>
        {
            var p = await db.AdminPolicies.FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return Results.NotFound();
            if (p.Status != AdminPolicyStatus.Draft) return Results.Problem("Chỉ sửa được bản nháp – hãy tạo phiên bản mới.", statusCode: 409);
            if (req.Platform is not null && !Platforms.IsValid(req.Platform)) return Results.Problem("Sàn không hợp lệ.", statusCode: 400);
            if (req.Group is not null && !PolicyGroups.All.Contains(req.Group)) return Results.Problem("Nhóm chính sách không hợp lệ.", statusCode: 400);
            if (req.FeeType is not null && !FeeTypes.All.Contains(req.FeeType)) return Results.Problem("Loại phí không hợp lệ.", statusCode: 400);
            if (req.Category is { Length: > 0 } cat && !Categories.Level1.Contains(cat)) return Results.Problem("Danh mục không hợp lệ.", statusCode: 400);
            var before = Snapshot(p);
            if (req.Name is not null) p.Name = req.Name.Trim();
            if (req.Platform is not null) p.Platform = req.Platform;
            if (req.Group is not null) p.Group = req.Group;
            if (req.Announced is not null) p.Announced = req.Announced;
            if (req.Effective is not null) p.Effective = req.Effective;
            if (req.SourceUrl is not null) p.SourceUrl = req.SourceUrl.Trim();
            if (req.Text is not null) p.Text = req.Text;
            if (req.ClearFee) { p.FeeType = null; p.OldValue = null; p.NewValue = null; }
            if (req.FeeType is not null) p.FeeType = req.FeeType;
            if (req.Category is not null) p.Category = req.Category.Length == 0 ? null : req.Category;
            if (req.OldValue is not null) p.OldValue = req.OldValue;
            if (req.NewValue is not null) p.NewValue = req.NewValue;
            if (p.FeeType is not null and not FeeTypes.Fixed && (p.NewValue > 1 || p.OldValue > 1))
                return Results.Problem("Phí % nhập dạng tỷ lệ 0–1 (VD 0.13 = 13%).", statusCode: 400);
            if (req.Analysis is { Count: > 0 }) p.Analysis = JsonSerializer.Serialize(req.Analysis);
            else await svc.ReanalyzeAsync(p);
            p.UpdatedAt = DateTime.UtcNow;
            db.AdminLog(u.UserId(), await ActorName(db, u), "Chỉnh sửa kết quả phân tích", "policy", p.Code, before, Snapshot(p));
            await db.SaveChangesAsync();
            return Results.Ok(new { p.Id, p.Code, p.Status });
        });

        // Lưu bản nháp (đã xác nhận kết quả AI) – ghi nhật ký
        g.MapPost("/policies/{id:int}/draft", async (int id, ClaimsPrincipal u, AppDbContext db) =>
        {
            var p = await db.AdminPolicies.FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return Results.NotFound();
            if (p.Status != AdminPolicyStatus.Draft) return Results.Problem("Chính sách không ở trạng thái nháp.", statusCode: 409);
            p.UpdatedAt = DateTime.UtcNow;
            db.AdminLog(u.UserId(), await ActorName(db, u), "Lưu bản nháp chính sách", "policy", p.Code);
            await db.SaveChangesAsync();
            return Results.Ok(new { p.Id, p.Status });
        });

        // Công bố lên PLATFORM-SHOCK AI: lưu phiên bản, cập nhật trạng thái, hiển thị thay đổi cho người dùng
        g.MapPost("/policies/{id:int}/publish", async (int id, AdminReason req, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc) =>
        {
            var p = await db.AdminPolicies.FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return Results.NotFound();
            if (p.Status != AdminPolicyStatus.Draft) return Results.Problem("Chỉ công bố được bản nháp đã xác minh.", statusCode: 409);
            var missing = new List<string>();
            if (p.Effective is null) missing.Add("ngày hiệu lực");
            if (string.IsNullOrWhiteSpace(p.SourceUrl)) missing.Add("nguồn tài liệu");
            if (missing.Count > 0) return Results.Problem($"Thiếu {string.Join(", ", missing)} – Admin cần xác minh trước khi công bố.", statusCode: 400);
            var before = Snapshot(p);
            var n = await svc.PublishAsync(p);
            db.AdminLog(u.UserId(), await ActorName(db, u), "Công bố chính sách", "policy", $"{p.Code} · {Platforms.Names[p.Platform]}", before, Snapshot(p), req.Reason);
            if (p.FeeType is not null) db.AdminLog(u.UserId(), await ActorName(db, u), "Cập nhật biểu phí qua quy trình chính sách", "policy", p.Code, null, new { companies = n });
            await db.SaveChangesAsync();
            return Results.Ok(new { p.Id, p.Status, appliedCompanies = n });
        });

        // Từ chối tài liệu nếu sai nguồn hoặc không hợp lệ
        g.MapPost("/policies/{id:int}/reject", async (int id, AdminReason req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var p = await db.AdminPolicies.FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return Results.NotFound();
            if (p.Status != AdminPolicyStatus.Draft) return Results.Problem("Chỉ từ chối được bản nháp.", statusCode: 409);
            if (string.IsNullOrWhiteSpace(req.Reason)) return Results.Problem("Vui lòng nhập lý do từ chối.", statusCode: 400);
            var before = Snapshot(p);
            p.Status = AdminPolicyStatus.Rejected; p.RejectReason = req.Reason.Trim(); p.UpdatedAt = DateTime.UtcNow;
            db.AdminLog(u.UserId(), await ActorName(db, u), "Từ chối tài liệu chính sách", "policy", p.Code, before, Snapshot(p), req.Reason);
            await db.SaveChangesAsync();
            return Results.Ok(new { p.Id, p.Status });
        });

        // Chuyển trạng thái: ngừng áp dụng / khôi phục
        g.MapPost("/policies/{id:int}/status", async (int id, AdminStatusRequest req, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc) =>
        {
            var p = await db.AdminPolicies.FirstOrDefaultAsync(x => x.Id == id);
            if (p is null) return Results.NotFound();
            var before = Snapshot(p);
            if (req.Status == "stopped")
            {
                if (p.Status != AdminPolicyStatus.Published) return Results.Problem("Chỉ ngừng áp dụng được chính sách đã công bố.", statusCode: 409);
                await svc.StopAsync(p);
            }
            else
            {
                if (p.Status != AdminPolicyStatus.Stopped) return Results.Problem("Chỉ khôi phục được chính sách đã ngừng áp dụng.", statusCode: 409);
                p.Status = AdminPolicyStatus.Published; p.UpdatedAt = DateTime.UtcNow;
            }
            db.AdminLog(u.UserId(), await ActorName(db, u), req.Status == "stopped" ? "Ngừng áp dụng chính sách" : "Khôi phục chính sách", "policy", p.Code, before, Snapshot(p), req.Reason);
            await db.SaveChangesAsync();
            return Results.Ok(new { p.Id, p.Status });
        });

        // ======================= Trang 3 – Doanh nghiệp & hỗ trợ =======================
        g.MapGet("/companies", async (string? q, string? status, string? plan, DateOnly? from, DateOnly? to, AppDbContext db) =>
        {
            var cos = await db.Companies.AsNoTracking().Where(c => !c.IsSystem).OrderBy(c => c.Id).ToListAsync();
            var users = await db.Users.AsNoTracking().Where(x => x.Role == Roles.User).ToListAsync();
            var term = q?.Trim().ToLowerInvariant();
            return Results.Ok(cos.Select(c => (c, email: users.Where(x => x.CompanyId == c.Id).OrderBy(x => x.Id).Select(x => x.Email).FirstOrDefault() ?? ""))
                .Where(x => string.IsNullOrEmpty(term) || (x.c.Name + " " + x.email).ToLowerInvariant().Contains(term))
                .Where(x => string.IsNullOrEmpty(status) || x.c.Status == status)
                .Where(x => string.IsNullOrEmpty(plan) || x.c.Plan == plan)
                .Where(x => from is null || DateOnly.FromDateTime(x.c.CreatedAt) >= from)
                .Where(x => to is null || DateOnly.FromDateTime(x.c.CreatedAt) <= to)
                .Select(x => new { x.c.Id, code = CompanyCode(x.c), x.c.Name, x.email, x.c.CreatedAt, x.c.Status, x.c.Plan, x.c.PlanExpires, x.c.Onboarded }));
        });

        g.MapGet("/companies/{id:int}", async (int id, AppDbContext db) =>
        {
            var c = await db.Companies.AsNoTracking().Include(x => x.Shops).FirstOrDefaultAsync(x => x.Id == id && !x.IsSystem);
            if (c is null) return Results.NotFound();
            var users = await db.Users.AsNoTracking().Where(x => x.CompanyId == id).OrderBy(x => x.Id).ToListAsync();
            var support = await db.SupportRequests.AsNoTracking().Where(s => s.CompanyId == id).OrderByDescending(s => s.CreatedAt).ToListAsync();
            var logs = await db.AdminLogs.AsNoTracking().Where(l => l.Module == "company" && l.Target.StartsWith(CompanyCode(c))).OrderByDescending(l => l.CreatedAt).Take(20).ToListAsync();
            return Results.Ok(new
            {
                c.Id, code = CompanyCode(c), c.Name, c.TaxCode, c.BusinessType, c.Representative, c.Phone, c.ContactEmail, email = users.FirstOrDefault()?.Email,
                c.CreatedAt, c.Plan, c.PlanExpires, c.Status, c.Onboarded, userCount = users.Count, shopCount = c.Shops.Count,
                support = support.Select(SupportView), history = logs,
            });
        });

        // Khóa / mở khóa tài khoản theo quy trình (bắt buộc lý do khi khóa)
        g.MapPost("/companies/{id:int}/lock", async (int id, CompanyLockRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await db.Companies.FirstOrDefaultAsync(x => x.Id == id && !x.IsSystem);
            if (c is null) return Results.NotFound();
            if (req.Locked && string.IsNullOrWhiteSpace(req.Reason)) return Results.Problem("Vui lòng nhập lý do khóa tài khoản.", statusCode: 400);
            var before = new { c.Status };
            c.Status = req.Locked ? CompanyStatus.Locked : CompanyStatus.Active;
            db.AdminLog(u.UserId(), await ActorName(db, u), req.Locked ? "Khóa tài khoản" : "Mở khóa tài khoản", "company", $"{CompanyCode(c)} · {c.Name}", before, new { c.Status }, req.Reason);
            db.Log(c.Id, req.Locked ? "Tài khoản bị quản trị viên tạm khóa" : "Tài khoản được mở khóa");
            await db.SaveChangesAsync();
            return Results.Ok(new { c.Id, c.Status });
        });

        g.MapPut("/companies/{id:int}/plan", async (int id, CompanyPlanRequest req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var c = await db.Companies.FirstOrDefaultAsync(x => x.Id == id && !x.IsSystem);
            if (c is null) return Results.NotFound();
            var before = new { c.Plan, c.PlanExpires };
            c.Plan = req.Plan; c.PlanExpires = req.Expires;
            db.AdminLog(u.UserId(), await ActorName(db, u), "Cập nhật gói dịch vụ", "company", $"{CompanyCode(c)} · {c.Name}", before, new { c.Plan, c.PlanExpires });
            await db.SaveChangesAsync();
            return Results.Ok(new { c.Id, c.Plan, c.PlanExpires });
        });

        g.MapGet("/support", async (string? status, string? category, AppDbContext db) =>
        {
            var list = await db.SupportRequests.AsNoTracking().OrderByDescending(s => s.CreatedAt).ToListAsync();
            var cos = await db.Companies.AsNoTracking().ToDictionaryAsync(c => c.Id);
            return Results.Ok(list.Where(s => string.IsNullOrEmpty(status) || s.Status == status)
                .Where(s => string.IsNullOrEmpty(category) || s.Category == category)
                .Select(s => new
                {
                    s.Id, s.Category, categoryName = SupportCategories[s.Category], s.Title, s.Content, s.Status, s.Department, s.Response, s.CreatedAt, s.UpdatedAt,
                    companyId = s.CompanyId, company = cos.TryGetValue(s.CompanyId, out var c) ? c.Name : "", companyCode = cos.TryGetValue(s.CompanyId, out var c2) ? CompanyCode(c2) : "",
                }));
        });

        // Tiếp nhận, phản hồi, chuyển bộ phận phụ trách, cập nhật trạng thái (Admin không sửa dữ liệu kinh doanh của người dùng)
        g.MapPut("/support/{id:int}", async (int id, SupportUpdate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var s = await db.SupportRequests.FirstOrDefaultAsync(x => x.Id == id);
            if (s is null) return Results.NotFound();
            var before = new { s.Status, s.Department, s.Response };
            if (req.Status is not null) s.Status = req.Status;
            if (req.Department is not null) { s.Department = req.Department; if (req.Status is null) s.Status = "forwarded"; }
            if (req.Response is not null) s.Response = req.Response;
            if (req.Status is null && req.Department is null && req.Response is not null && s.Status == "new") s.Status = "processing";
            s.UpdatedAt = DateTime.UtcNow;
            var co = await db.Companies.FirstAsync(c => c.Id == s.CompanyId);
            db.AdminLog(u.UserId(), await ActorName(db, u), "Xử lý yêu cầu hỗ trợ", "support", $"#{s.Id} · {CompanyCode(co)} · {s.Title}", before, new { s.Status, s.Department, s.Response });
            await db.SaveChangesAsync();
            return Results.Ok(SupportView(s));
        });

        // ======================= Trang 4 – Nhật ký hoạt động =======================
        g.MapGet("/logs", async (string? actor, string? action, string? module, string? status, DateOnly? from, DateOnly? to, AppDbContext db) =>
        {
            var list = await db.AdminLogs.AsNoTracking().OrderByDescending(l => l.CreatedAt).Take(1000).ToListAsync();
            return Results.Ok(new
            {
                actors = list.Select(l => l.ActorName).Distinct().Order(),
                actions = list.Select(l => l.Action).Distinct().Order(),
                items = list.Where(l => string.IsNullOrEmpty(actor) || l.ActorName == actor)
                    .Where(l => string.IsNullOrEmpty(action) || l.Action == action)
                    .Where(l => string.IsNullOrEmpty(module) || l.Module == module)
                    .Where(l => string.IsNullOrEmpty(status) || l.Status == status)
                    .Where(l => from is null || DateOnly.FromDateTime(l.CreatedAt) >= from)
                    .Where(l => to is null || DateOnly.FromDateTime(l.CreatedAt) <= to)
                    .Take(300),
            });
        });

        g.MapGet("/logs/{id:int}", async (int id, AppDbContext db) =>
            await db.AdminLogs.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id) is { } l ? Results.Ok(l) : Results.NotFound());
    }

    public static string CompanyCode(Company c) => $"DN{c.Id:000}";

    static object SupportView(SupportRequest s) => new
    {
        s.Id, s.Category, categoryName = SupportCategories.GetValueOrDefault(s.Category, s.Category), s.Title, s.Content, s.Status, s.Department, s.Response, s.CreatedAt, s.UpdatedAt,
    };

    static async Task<string> ActorName(AppDbContext db, ClaimsPrincipal u) =>
        (await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == u.UserId()))?.Name ?? "Admin";

    static object Snapshot(AdminPolicy p) => new
    {
        p.Code, p.Name, p.Platform, p.Group, p.Status, p.Version, p.FeeType, p.Category, p.OldValue, p.NewValue, p.Effective, p.Announced, p.SourceUrl,
    };

    static async Task<object> Detail(AppDbContext db, AdminPolicy p, List<AdminPolicy> all, DateOnly today)
    {
        // Chuỗi phiên bản: lùi theo PreviousId và tiến theo các bản trỏ về
        var chain = new List<AdminPolicy>();
        for (var cur = p; cur is not null; cur = cur.PreviousId is { } pid ? all.FirstOrDefault(a => a.Id == pid) : null) chain.Add(cur);
        var forward = p;
        while (all.FirstOrDefault(a => a.PreviousId == forward.Id) is { } nxt) { chain.Insert(0, nxt); forward = nxt; }
        var codes = chain.Select(c => c.Code).ToList();
        var logs = await db.AdminLogs.AsNoTracking().Where(l => l.Module == "policy").OrderByDescending(l => l.CreatedAt).ToListAsync();
        return new
        {
            p.Id, p.Code, p.Name, p.Platform, p.Group, p.Category, p.FeeType, p.OldValue, p.NewValue, p.Effective, p.Announced, p.SourceUrl, p.Text,
            p.FileName, hasFile = p.File is not null, p.Version, p.PreviousId, p.Confidence, p.InsufficientData, p.RejectReason, p.AppliedCompanies,
            p.CreatedBy, p.CreatedAt, p.UpdatedAt, p.PublishedAt, status = AdminPolicyService.DisplayStatus(p, all, today),
            analysis = JsonSerializer.Deserialize<List<AnalysisRow>>(p.Analysis) ?? [],
            versions = chain.Select(v => new { v.Id, v.Code, v.Version, v.Effective, status = AdminPolicyService.DisplayStatus(v, all, today), v.UpdatedAt }),
            history = logs.Where(l => codes.Any(c => l.Target.StartsWith(c))).Take(30),
        };
    }

    /// <summary>Tải file chính sách → AI đọc & trích xuất → đối chiếu → lưu bản nháp chờ Admin xác minh.</summary>
    static async Task<IResult> Upload(HttpRequest http, ClaimsPrincipal u, AppDbContext db, AdminPolicyService svc, AdminPolicy? prev)
    {
        if (!http.HasFormContentType) return Results.Problem("Gửi dạng multipart/form-data.", statusCode: 400);
        var form = await http.ReadFormAsync();
        string? F(string k) => form.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.ToString().Trim() : null;
        DateOnly? Dt(string k) => DateOnly.TryParse(F(k), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        var platform = F("platform") ?? prev?.Platform;
        var group = F("group") ?? prev?.Group;
        var name = F("name") ?? prev?.Name;
        if (!Platforms.IsValid(platform)) return Results.Problem("Chọn sàn thương mại điện tử (SHO/TTK/LAZ).", statusCode: 400);
        if (group is null || !PolicyGroups.All.Contains(group)) return Results.Problem("Chọn nhóm chính sách.", statusCode: 400);
        if (string.IsNullOrWhiteSpace(name)) return Results.Problem("Nhập tên tài liệu.", statusCode: 400);
        var file = form.Files.GetFile("file");
        var text = F("text") ?? "";
        byte[]? bytes = null;
        if (file is not null)
        {
            if (file.Length == 0 || file.Length > DataEndpoints.MaxUploadBytes) return Results.Problem("File rỗng hoặc vượt quá 20MB.", statusCode: 400);
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".pdf" or ".docx" or ".txt" or ".md")) return Results.Problem("Hỗ trợ file PDF, DOCX, TXT, MD.", statusCode: 400);
            await using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            bytes = ms.ToArray();
            if (ext != ".pdf" && text.Length == 0)
            {
                try { text = DocumentText.Read(new MemoryStream(bytes), file.FileName); }
                catch (Exception ex) when (ex is InvalidDataException or System.Xml.XmlException) { return Results.Problem(ex.Message, statusCode: 400); }
            }
        }
        if (bytes is null && text.Length == 0) return Results.Problem("Tải lên file chính sách hoặc dán nội dung văn bản.", statusCode: 400);
        var cat = F("category");
        if (cat is not null && !Categories.Level1.Contains(cat)) cat = null;

        var all = await db.AdminPolicies.AsNoTracking().ToListAsync();
        var p = new AdminPolicy
        {
            Platform = platform!, Group = group, Name = name!, Text = text, FileName = file?.FileName, File = bytes,
            Announced = Dt("announced"), Effective = Dt("effective"), SourceUrl = F("sourceUrl") ?? prev?.SourceUrl, Category = cat ?? prev?.Category,
            Status = AdminPolicyStatus.Draft, Version = (prev?.Version ?? 0) + 1, PreviousId = prev?.Id, CreatedBy = await ActorName(db, u),
        };
        AdminPolicyService.Extract(p);
        p.Code = AdminPolicyService.NextCode(all, p.Platform, p.Effective);
        db.AdminPolicies.Add(p);
        await db.SaveChangesAsync();
        await svc.ReanalyzeAsync(p);
        db.AdminLog(u.UserId(), p.CreatedBy, prev is null ? "Tải lên chính sách mới" : "Cập nhật phiên bản mới", "policy", $"{p.Code} · {Platforms.Names[p.Platform]}",
            prev is null ? null : new { prev.Code, prev.Version }, new { p.Code, p.Version, p.FileName });
        await db.SaveChangesAsync();
        return Results.Created($"/api/admin/policies/{p.Id}", await Detail(db, p, await db.AdminPolicies.AsNoTracking().ToListAsync(), DateOnly.FromDateTime(DateTime.Today)));
    }
}

/// <summary>Người dùng gửi yêu cầu hỗ trợ tới Admin và xem phản hồi.</summary>
public static class SupportEndpoints
{
    public static void MapSupportEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/support").WithTags("Support").RequireAuthorization();
        g.MapGet("/", async (ClaimsPrincipal u, AppDbContext db) =>
            Results.Ok((await db.SupportRequests.AsNoTracking().Where(s => s.CompanyId == u.CompanyId()).OrderByDescending(s => s.CreatedAt).ToListAsync())
                .Select(s => new { s.Id, s.Category, categoryName = AdminEndpoints.SupportCategories[s.Category], s.Title, s.Content, s.Status, s.Department, s.Response, s.CreatedAt, s.UpdatedAt })));
        g.MapPost("/", async (SupportCreate req, ClaimsPrincipal u, AppDbContext db) =>
        {
            var s = new SupportRequest { CompanyId = u.CompanyId(), UserId = u.UserId(), Category = req.Category, Title = req.Title.Trim(), Content = req.Content.Trim() };
            db.SupportRequests.Add(s);
            db.Log(s.CompanyId, $"Gửi yêu cầu hỗ trợ: {s.Title}");
            await db.SaveChangesAsync();
            return Results.Created($"/api/support/{s.Id}", new { s.Id, s.Status });
        });
    }
}
