namespace PlatformShock.Api.Services.Auth;

/// <summary>Cấu hình xác thực (section "Auth" trong appsettings / biến môi trường Auth__*).</summary>
public sealed class AuthOptions
{
    /// <summary>Khóa ký JWT, tối thiểu 32 ký tự. BẮT BUỘC đổi khi deploy (Auth__JwtKey).</summary>
    public string JwtKey { get; set; } = "";
    public string Issuer { get; set; } = "platform-shock-ai";
    public int TokenHours { get; set; } = 24;
    /// <summary>OAuth Client ID của Google. Để trống = tắt đăng nhập Google.</summary>
    public string? GoogleClientId { get; set; }
    /// <summary>Tạo sẵn tài khoản demo (demo@platformshock.ai / demo123) với dữ liệu mẫu.</summary>
    public bool SeedDemoUser { get; set; } = true;
}
