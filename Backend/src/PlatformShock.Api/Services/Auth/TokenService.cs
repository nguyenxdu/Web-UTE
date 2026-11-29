using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PlatformShock.Api.Domain;

namespace PlatformShock.Api.Services.Auth;

/// <summary>Phát hành JWT cho người dùng đã xác thực. Token mang userId + companyId.</summary>
public sealed class TokenService(IOptions<AuthOptions> options)
{
    public const string CompanyClaim = "company_id";
    public const string RoleClaim = "role";

    public static SymmetricSecurityKey SigningKey(string key) => new(Encoding.UTF8.GetBytes(key));

    public string Issue(User user)
    {
        var o = options.Value;
        var token = new JwtSecurityToken(
            issuer: o.Issuer,
            audience: o.Issuer,
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(CompanyClaim, user.CompanyId.ToString()),
                new Claim(RoleClaim, user.Role),
            ],
            expires: DateTime.UtcNow.AddHours(o.TokenHours),
            signingCredentials: new SigningCredentials(SigningKey(o.JwtKey), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

/// <summary>Đọc thông tin người dùng hiện tại từ JWT.</summary>
public static class ClaimsExtensions
{
    public static int CompanyId(this ClaimsPrincipal u) => int.Parse(u.FindFirstValue(TokenService.CompanyClaim)!);

    public static int UserId(this ClaimsPrincipal u) =>
        int.Parse(u.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? u.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
