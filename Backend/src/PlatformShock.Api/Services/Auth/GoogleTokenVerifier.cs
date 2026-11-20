using System.Text.Json;
using Microsoft.Extensions.Options;

namespace PlatformShock.Api.Services.Auth;

/// <summary>Thông tin tài khoản Google đã xác thực.</summary>
public sealed record GoogleIdentity(string Subject, string Email, string Name);

/// <summary>
/// Xác minh Google ID token (từ Google Identity Services ở frontend) qua endpoint tokeninfo của Google.
/// Kiểm tra: token hợp lệ, "aud" đúng Client ID của hệ thống, email đã xác minh.
/// </summary>
public sealed class GoogleTokenVerifier(HttpClient http, IOptions<AuthOptions> options)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(options.Value.GoogleClientId);

    public async Task<GoogleIdentity?> VerifyAsync(string idToken, CancellationToken ct)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(idToken)) return null;
        using var res = await http.GetAsync("https://oauth2.googleapis.com/tokeninfo?id_token=" + Uri.EscapeDataString(idToken), ct);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        string? Str(string k) => root.TryGetProperty(k, out var v) ? v.GetString() : null;
        if (Str("aud") != options.Value.GoogleClientId) return null;
        if (Str("email_verified") != "true") return null;
        var sub = Str("sub");
        var email = Str("email");
        return sub is null || email is null ? null : new GoogleIdentity(sub, email, Str("name") ?? email);
    }
}
