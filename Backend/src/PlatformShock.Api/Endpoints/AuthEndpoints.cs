using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Contracts;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;

namespace PlatformShock.Api.Endpoints;

/// <summary>Bước 1 (M1) – Đăng ký / Đăng nhập bằng email hoặc Google, tài khoản demo.</summary>
public static class AuthEndpoints
{
    static IResult Locked() => Results.Problem("Tài khoản doanh nghiệp đang bị tạm khóa. Vui lòng liên hệ quản trị viên PLATFORM-SHOCK AI.", statusCode: StatusCodes.Status403Forbidden);

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth");
        // Endpoint nhận mật khẩu/token: giới hạn tần suất theo IP để chống dò mật khẩu
        var cred = g.MapGroup("").RequireRateLimiting("auth");

        // Đăng ký: tạo doanh nghiệp + tài khoản, trả token. Chưa onboard → frontend chuyển sang thiết lập.
        cred.MapPost("/register", async (RegisterRequest req, AccountService accounts, TokenService tokens) =>
        {
            if (await accounts.FindByEmailAsync(req.Email) is not null)
                return Results.Problem("Email đã được đăng ký.", statusCode: StatusCodes.Status409Conflict);
            var user = await accounts.CreateAsync(req.Email, req.Password, req.CompanyName, req.Name);
            return Results.Ok(new { token = tokens.Issue(user), onboarded = false });
        });

        cred.MapPost("/login", async (LoginRequest req, AccountService accounts, TokenService tokens, AppDbContext db) =>
        {
            var user = await accounts.FindByEmailAsync(req.Email);
            if (user is null || !AccountService.CheckPassword(user, req.Password))
            {
                if (user?.Role == Roles.Admin)
                {
                    db.AdminLog(user.Id, user.Name, "Đăng nhập", "auth", user.Email, status: "failed", reason: "Sai mật khẩu");
                    await db.SaveChangesAsync();
                }
                return Results.Problem("Email hoặc mật khẩu không đúng.", statusCode: StatusCodes.Status401Unauthorized);
            }
            var company = await db.Companies.FindAsync(user.CompanyId);
            if (company!.Status == CompanyStatus.Locked) return Locked();
            if (user.Role == Roles.Admin) db.AdminLog(user.Id, user.Name, "Đăng nhập", "auth", user.Email);
            else db.Log(user.CompanyId, "Đăng nhập bằng email");
            await db.SaveChangesAsync();
            return Results.Ok(new { token = tokens.Issue(user), onboarded = company.Onboarded, role = user.Role });
        });

        // Đăng nhập Google: frontend gửi ID token từ Google Identity Services.
        cred.MapPost("/google", async (GoogleLoginRequest req, GoogleTokenVerifier google, AccountService accounts, TokenService tokens, AppDbContext db, CancellationToken ct) =>
        {
            if (!google.Enabled)
                return Results.Problem("Đăng nhập Google chưa được cấu hình (Auth__GoogleClientId).", statusCode: StatusCodes.Status501NotImplemented);
            var id = await google.VerifyAsync(req.IdToken, ct);
            if (id is null) return Results.Problem("Google token không hợp lệ.", statusCode: StatusCodes.Status401Unauthorized);

            var user = await db.Users.FirstOrDefaultAsync(u => u.GoogleSubject == id.Subject) ?? await accounts.FindByEmailAsync(id.Email);
            if (user is null)
                user = await accounts.CreateAsync(id.Email, null, req.CompanyName ?? id.Name, id.Name, id.Subject);
            else if (user.GoogleSubject is null) user.GoogleSubject = id.Subject; // liên kết tài khoản email sẵn có
            var company = await db.Companies.FindAsync(user.CompanyId);
            if (company!.Status == CompanyStatus.Locked) return Locked();
            db.Log(user.CompanyId, "Đăng nhập bằng Google");
            await db.SaveChangesAsync();
            return Results.Ok(new { token = tokens.Issue(user), onboarded = company.Onboarded, role = user.Role });
        });

        // Vào chế độ demo (dữ liệu mẫu, đã onboard sẵn)
        cred.MapPost("/demo", async (AccountService accounts, TokenService tokens, AppDbContext db) =>
        {
            await accounts.EnsureDemoUserAsync();
            var user = (await accounts.FindByEmailAsync(SeedData.DemoEmail))!;
            if ((await db.Companies.FindAsync(user.CompanyId))!.Status == CompanyStatus.Locked) return Locked();
            db.Log(user.CompanyId, "Vào chế độ demo");
            await db.SaveChangesAsync();
            return Results.Ok(new { token = tokens.Issue(user), onboarded = true });
        });

        // Cấu hình công khai cho frontend (bật nút Google nếu đã có Client ID)
        g.MapGet("/config", (Microsoft.Extensions.Options.IOptions<AuthOptions> o) =>
            Results.Ok(new { googleClientId = string.IsNullOrWhiteSpace(o.Value.GoogleClientId) ? null : o.Value.GoogleClientId }));

        g.MapGet("/me",async (ClaimsPrincipal principal, AppDbContext db) =>
        {
            var u = await db.Users.AsNoTracking().Include(x => x.Company).FirstOrDefaultAsync(x => x.Id == principal.UserId());
            if (u is null) return Results.Unauthorized();
            if (u.Company.Status == CompanyStatus.Locked) return Locked();
            return Results.Ok(new
            {
                u.Id, u.Email, u.Name, u.Role, hasPassword = u.PasswordHash is not null,
                company = new { u.Company.Id, u.Company.Name, u.Company.Code, u.Company.Onboarded, u.Company.Connected },
            });
        }).RequireAuthorization();

        // Đăng xuất: ghi nhận vào nhật ký (JWT không trạng thái – frontend xóa token)
        g.MapPost("/logout", async (ClaimsPrincipal principal, AppDbContext db) =>
        {
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == principal.UserId());
            if (u is null) return Results.NoContent();
            if (u.Role == Roles.Admin) db.AdminLog(u.Id, u.Name, "Đăng xuất", "auth", u.Email);
            else db.Log(u.CompanyId, "Đăng xuất");
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        // Xác thực lại mật khẩu trước thao tác nhạy cảm (mở khóa chỉnh sửa thông tin doanh nghiệp)
        cred.MapPost("/verify-password", async (VerifyPasswordRequest req, ClaimsPrincipal principal, AppDbContext db) =>
        {
            var u = await db.Users.FirstOrDefaultAsync(x => x.Id == principal.UserId());
            if (u is null) return Results.Unauthorized();
            if (u.PasswordHash is null) return Results.Ok(new { verified = true, passwordRequired = false });
            return AccountService.CheckPassword(u, req.Password ?? "")
                ? Results.Ok(new { verified = true, passwordRequired = true })
                : Results.Problem("Mật khẩu không đúng.", statusCode: StatusCodes.Status403Forbidden);
        }).RequireAuthorization();
    }
}
