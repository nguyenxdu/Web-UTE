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
    /// <summary>Tạo sẵn tài khoản System Admin (AdminEmail / AdminPassword). Đổi mật khẩu khi deploy (Auth__AdminPassword).</summary>
    public bool SeedAdmin { get; set; } = true;
    public string AdminEmail { get; set; } = "admin@platformshock.ai";
    public string AdminPassword { get; set; } = "admin123";
    /// <summary>File lưu khóa JWT tự sinh khi không cấu hình JwtKey (nên nằm trong volume để giữ phiên đăng nhập khi restart).</summary>
    public string KeyFile { get; set; } = "data/jwt.key";

    /// <summary>
    /// Khóa JWT: dùng giá trị cấu hình nếu có; nếu không thì đọc/tạo khóa ngẫu nhiên 256-bit trong KeyFile.
    /// Nhờ vậy chạy là được ngay, không cần tự đặt bí mật, và khóa không nằm trong mã nguồn.
    /// </summary>
    public static string ResolveJwtKey(AuthOptions o, string contentRoot)
    {
        if (!string.IsNullOrWhiteSpace(o.JwtKey))
            return o.JwtKey.Length >= 32 ? o.JwtKey : throw new InvalidOperationException("Auth:JwtKey phải dài tối thiểu 32 ký tự.");
        var path = Path.GetFullPath(Path.Combine(contentRoot, o.KeyFile));
        if (File.Exists(path)) return File.ReadAllText(path).Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(path, key);
        return key;
    }
}
