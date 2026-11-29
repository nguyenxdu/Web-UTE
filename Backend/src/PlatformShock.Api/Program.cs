// =====================================================================
// PLATFORM-SHOCK AI – Backend (.NET 10 Minimal API)
// Điểm khởi động: cấu hình DI, DB, xác thực JWT, rate limit, validation,
// phục vụ frontend tĩnh và đăng ký các nhóm endpoint.
// =====================================================================
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PlatformShock.Api.Data;
using PlatformShock.Api.Endpoints;
using PlatformShock.Api.Services;
using PlatformShock.Api.Services.Auth;

// Số liệu trả về / file CSV luôn dùng dấu chấm thập phân, không phụ thuộc locale máy chủ
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;

// ---------- Cấu hình xác thực ----------
builder.Services.Configure<AuthOptions>(cfg.GetSection("Auth"));
var auth = cfg.GetSection("Auth").Get<AuthOptions>() ?? new AuthOptions();
auth.JwtKey = AuthOptions.ResolveJwtKey(auth, builder.Environment.ContentRootPath); // cấu hình hoặc tự sinh
builder.Services.PostConfigure<AuthOptions>(o => o.JwtKey = auth.JwtKey);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false; // giữ nguyên tên claim "sub", "company_id"
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = auth.Issuer,
        ValidAudience = auth.Issuer,
        IssuerSigningKey = TokenService.SigningKey(auth.JwtKey),
        ClockSkew = TimeSpan.FromMinutes(1),
    };
});
builder.Services.AddAuthorization(o => o.AddPolicy("admin", p => p.RequireClaim(TokenService.RoleClaim, PlatformShock.Api.Domain.Roles.Admin)));

// ---------- Database (PostgreSQL; Database:Provider=sqlite cho dev/test) ----------
var conn = cfg.GetConnectionString("Default")
           ?? throw new InvalidOperationException("Thiếu ConnectionStrings:Default (chuỗi kết nối database).");
builder.Services.AddDbContext<AppDbContext>(o => o.UseConfiguredProvider(cfg, conn));

// ---------- Dịch vụ nghiệp vụ ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<PolicyService>();
builder.Services.AddScoped<ShopService>();
builder.Services.AddScoped<AdminPolicyService>();
builder.Services.AddHttpClient<GoogleTokenVerifier>();
builder.Services.AddHostedService<PolicyActivationJob>();

// ---------- Hạ tầng API ----------
builder.Services.AddValidation();       // kiểm tra DataAnnotations trên request body
builder.Services.AddProblemDetails();   // lỗi trả về chuẩn RFC 7807
builder.Services.AddOpenApi();          // tài liệu API: /openapi/v1.json
builder.Services.AddHealthChecks();
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    var origins = cfg.GetSection("Cors:Origins").Get<string[]>() ?? [];
    if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
}));
// Chống dò mật khẩu: tối đa 10 request/phút/IP cho nhóm /api/auth
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = cfg.GetValue("RateLimit:AuthPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// ---------- Khởi tạo DB + tài khoản demo ----------
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbStartup.InitializeAsync(db, cfg, app.Logger);
    await CategoryFeeSeed.EnsureAsync(db);
    var authOpt = scope.ServiceProvider.GetRequiredService<IOptions<AuthOptions>>().Value;
    if (authOpt.SeedDemoUser)
        await scope.ServiceProvider.GetRequiredService<AccountService>().EnsureDemoUserAsync();
    if (authOpt.SeedAdmin)
        await scope.ServiceProvider.GetRequiredService<AccountService>().EnsureAdminAsync(authOpt.AdminEmail, authOpt.AdminPassword);
    await AdminPolicySeed.EnsureAsync(db);
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();

// ---------- Frontend tĩnh ----------
// Chỉ phục vụ file .html/.js/.css ở cấp gốc thư mục frontend (không lộ mã nguồn, DB, tài liệu).
var frontend = cfg["Frontend:Path"];
if (!string.IsNullOrEmpty(frontend))
{
    var full = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, frontend));
    if (Directory.Exists(full))
    {
        var files = new PhysicalFileProvider(full);
        app.UseWhen(ctx => ctx.Request.Path == "/" || Regex.IsMatch(ctx.Request.Path.Value ?? "", @"^/[\w.\-]+\.(html|js|css)$"), b =>
        {
            b.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            b.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        });
        app.Logger.LogInformation("Phục vụ frontend từ {Path}", full);
    }
}

app.UseAuthentication();
app.UseAuthorization();
// Doanh nghiệp bị Admin tạm khóa: chặn mọi API nghiệp vụ (kể cả token đã cấp trước khi khóa)
app.Use(async (ctx, next) =>
{
    if (ctx.User.Identity?.IsAuthenticated == true && ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/auth")
        && ctx.User.FindFirst(TokenService.CompanyClaim)?.Value is { } cidText && int.TryParse(cidText, out var cid))
    {
        var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
        if (await db.Companies.AsNoTracking().AnyAsync(c => c.Id == cid && c.Status == PlatformShock.Api.Domain.CompanyStatus.Locked))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new { title = "Forbidden", status = 403, detail = "Tài khoản doanh nghiệp đang bị tạm khóa. Vui lòng liên hệ quản trị viên PLATFORM-SHOCK AI." });
            return;
        }
    }
    await next();
});
app.UseRateLimiter();

app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapGet("/api", () => new { name = "PLATFORM-SHOCK AI API", version = "1.0", docs = "/openapi/v1.json" }).WithTags("Info");

app.MapAuthEndpoints();
app.MapCompanyEndpoints();
app.MapDataEndpoints();
app.MapSkuEndpoints();
app.MapPolicyEndpoints();
app.MapLibraryEndpoints();
app.MapPricingEndpoints();
app.MapFeeSimEndpoints();
app.MapAdminEndpoints();
app.MapSupportEndpoints();
app.MapAnalysisEndpoints();
app.MapAlertEndpoints();
app.MapReportEndpoints();
app.MapAssistantEndpoints();

app.Run();

/// <summary>Cho phép project test dùng WebApplicationFactory&lt;Program&gt;.</summary>
public partial class Program;
