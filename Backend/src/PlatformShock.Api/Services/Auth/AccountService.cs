using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PlatformShock.Api.Data;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Auth;

/// <summary>
/// Tạo tài khoản + doanh nghiệp mới (kèm biểu phí, thư viện chính sách mặc định),
/// kiểm tra mật khẩu (PBKDF2 qua PasswordHasher của ASP.NET Core Identity).
/// </summary>
public sealed class AccountService(AppDbContext db)
{
    static readonly PasswordHasher<User> Hasher = new();

    public Task<User?> FindByEmailAsync(string email) =>
        db.Users.FirstOrDefaultAsync(u => u.Email == email.Trim().ToLowerInvariant());

    public async Task<User> CreateAsync(string email, string? password, string companyName, string? name = null, string? googleSubject = null)
    {
        var company = new Company { Name = companyName.Trim(), Code = SuggestCode(companyName) };
        db.Companies.Add(company);
        await db.SaveChangesAsync();             // cần Id để gắn dữ liệu mặc định
        SeedData.AddCompanyDefaults(db, company);

        var user = new User
        {
            Email = email.Trim().ToLowerInvariant(),
            Name = string.IsNullOrWhiteSpace(name) ? email.Split('@')[0] : name.Trim(),
            CompanyId = company.Id,
            GoogleSubject = googleSubject,
        };
        if (password is not null) user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        db.Activities.Add(new ActivityLog { CompanyId = company.Id, Text = googleSubject is null ? "Tạo tài khoản bằng email" : "Tạo tài khoản bằng Google" });
        await db.SaveChangesAsync();
        return user;
    }

    public static bool CheckPassword(User user, string password) =>
        user.PasswordHash is not null &&
        Hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;

    /// <summary>Tài khoản demo đã onboard sẵn với dữ liệu mẫu (giống nút "Xem demo" ở frontend).</summary>
    public async Task EnsureDemoUserAsync()
    {
        if (await FindByEmailAsync(SeedData.DemoEmail) is not null) return;
        var user = await CreateAsync(SeedData.DemoEmail, SeedData.DemoPassword, "Công ty TNHH ABC Việt Nam", "Nguyễn Thị Trâm");
        var c = await db.Companies.Include(x => x.Shops).FirstAsync(x => x.Id == user.CompanyId);
        c.Code = "ABC"; c.TaxCode = "0312345678"; c.Connected = true; c.Onboarded = true;
        c.BusinessType = "Công ty TNHH"; c.Representative = "Nguyễn Thị Trâm"; c.Phone = "0901234567"; c.ContactEmail = "lienhe@abc.vn";
        SeedData.AddDemoShops(c);
        await db.SaveChangesAsync();
        await SeedData.LoadSampleDataAsync(db, c.Id);
    }

    /// <summary>
    /// Tài khoản System Admin: gắn với một "doanh nghiệp hệ thống" (IsSystem) không có dữ liệu kinh doanh,
    /// không xuất hiện trong danh sách doanh nghiệp.
    /// </summary>
    public async Task EnsureAdminAsync(string email, string password)
    {
        if (await FindByEmailAsync(email) is not null) return;
        var company = new Company { Name = "PLATFORM-SHOCK AI (Quản trị hệ thống)", Code = "SYS", BusinessType = "Công ty TNHH", Onboarded = true, Connected = true, IsSystem = true };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        var user = new User { Email = email.Trim().ToLowerInvariant(), Name = "System Admin", CompanyId = company.Id, Role = Roles.Admin };
        user.PasswordHash = Hasher.HashPassword(user, password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
    }

    /// <summary>"Công ty TNHH ABC Việt Nam" → "ABC" (chữ in hoa đầu tiên dài ≥2), tối đa 6 ký tự.</summary>
    public static string SuggestCode(string companyName)
    {
        var skip = new HashSet<string> { "CONG", "CÔNG", "TY", "TNHH", "CP", "CỔ", "PHẦN", "MTV" };
        var word = companyName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToUpperInvariant())
            .FirstOrDefault(w => !skip.Contains(w) && w.All(char.IsAsciiLetterOrDigit)) ?? "ABC";
        return word.Length > 6 ? word[..6] : word;
    }
}
